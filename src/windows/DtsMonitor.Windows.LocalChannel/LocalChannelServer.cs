using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;

namespace DtsMonitor.Windows.LocalChannel;

/// <summary>Traitement d'une requête ; l'identité de l'appelant est établie par le serveur.</summary>
/// <param name="request">Requête.</param>
/// <param name="caller">Appelant.</param>
/// <param name="cancellationToken">Annulation.</param>
/// <returns>Réponse.</returns>
public delegate Task<LocalResponse> LocalRequestHandler(LocalRequest request, CallerIdentity caller, CancellationToken cancellationToken);

/// <summary>
/// Serveur du canal local : canal nommé interdit au réseau (refus explicite de l'identité NETWORK), connexion
/// autorisée aux utilisateurs authentifiés de la machine sans droit de créer une instance concurrente.
/// L'identité Windows de l'appelant est lue par le service lui-même (niveau « identification ») ; aucune
/// déclaration de rôle venant de l'interface n'est prise en compte.
/// </summary>
public sealed class LocalChannelServer
{
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(5);

    private readonly string _pipeName;
    private readonly LocalRequestHandler _handler;
    private readonly int _instances;
    private readonly Action<Exception>? _onError;

    /// <summary>Crée le serveur.</summary>
    /// <param name="handler">Traitement des requêtes.</param>
    /// <param name="pipeName">Nom du canal.</param>
    /// <param name="instances">Connexions simultanées.</param>
    /// <param name="onError">Signalement des erreurs internes (journal du service) ; le détail n'est jamais renvoyé à l'interface.</param>
    public LocalChannelServer(LocalRequestHandler handler, string pipeName = LocalChannelProtocol.PipeName, int instances = 4, Action<Exception>? onError = null)
    {
        ArgumentNullException.ThrowIfNull(handler);
        ArgumentException.ThrowIfNullOrWhiteSpace(pipeName);
        ArgumentOutOfRangeException.ThrowIfLessThan(instances, 1);
        _handler = handler;
        _pipeName = pipeName;
        _instances = instances;
        _onError = onError;
    }

    /// <summary>Droits du canal.</summary>
    /// <returns>Descripteur de sécurité.</returns>
    public static PipeSecurity CreateSecurity()
    {
        var security = new PipeSecurity();
        using var current = WindowsIdentity.GetCurrent();
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.AuthenticatedUserSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        security.AddAccessRule(new PipeAccessRule(current.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        return security;
    }

    /// <summary>Accepte les connexions jusqu'à l'arrêt.</summary>
    /// <param name="stoppingToken">Arrêt du service.</param>
    /// <returns>Tâche de fond.</returns>
    public Task RunAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(Enumerable.Range(0, _instances).Select(_ => ListenAsync(stoppingToken)));

    private async Task ListenAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            NamedPipeServerStream pipe;
            try
            {
                pipe = NamedPipeServerStreamAcl.Create(
                    _pipeName,
                    PipeDirection.InOut,
                    _instances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous,
                    LocalChannelProtocol.MaxMessageBytes,
                    LocalChannelProtocol.MaxMessageBytes,
                    CreateSecurity());
            }
            catch (IOException)
            {
                // Toutes les instances sont occupées : nouvel essai après une courte attente.
                await Task.Delay(TimeSpan.FromMilliseconds(200), stoppingToken).ConfigureAwait(false);
                continue;
            }

            await using (pipe)
            {
                try
                {
                    await pipe.WaitForConnectionAsync(stoppingToken).ConfigureAwait(false);

                    // L'emprunt d'identité est confiné à une tâche distincte : sous .NET, il se propagerait sinon au
                    // contexte d'exécution des traitements suivants, qui perdraient les droits du service.
                    var caller = await Task.Run(() => Identify(pipe), stoppingToken).ConfigureAwait(false);
                    if (caller is not null && IsRunningAsSelf())
                    {
                        await ServeAsync(pipe, caller, stoppingToken).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception exception) when (exception is IOException or LocalChannelException or OperationCanceledException or UnauthorizedAccessException)
                {
                    // Client fermé, trame invalide ou inactivité : la connexion est abandonnée, le serveur continue.
                }
            }
        }
    }

    /// <summary>Vérifie qu'aucun emprunt d'identité n'est actif avant de traiter une requête.</summary>
    /// <returns><see langword="true"/> si le service agit sous sa propre identité.</returns>
    internal static bool IsRunningAsSelf()
    {
        using var impersonated = WindowsIdentity.GetCurrent(ifImpersonating: true);
        return impersonated is null;
    }

    private static CallerIdentity? Identify(NamedPipeServerStream pipe)
    {
        CallerIdentity? caller = null;
        try
        {
            pipe.RunAsClient(() =>
            {
                using var identity = WindowsIdentity.GetCurrent(TokenAccessLevels.Query);
                var administrator = new WindowsPrincipal(identity).IsInRole(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
                caller = new CallerIdentity(identity.Name, identity.User?.Value, administrator);
            });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Client sans niveau « identification » : connexion refusée.
            return null;
        }

        return caller;
    }

    private async Task ServeAsync(NamedPipeServerStream pipe, CallerIdentity caller, CancellationToken stoppingToken)
    {
        while (pipe.IsConnected)
        {
            using var idle = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            idle.CancelAfter(IdleTimeout);
            var request = await MessageFraming.ReadAsync(pipe, LocalChannelJson.Default.LocalRequest, idle.Token).ConfigureAwait(false);
            if (request is null)
            {
                return;
            }

            LocalResponse response;
            if (request.Version != LocalChannelProtocol.Version)
            {
                response = LocalResponse.Failure(LocalChannelErrors.UnsupportedVersion, $"Version {request.Version} non prise en charge (attendue : {LocalChannelProtocol.Version}).");
            }
            else
            {
                try
                {
                    response = await _handler(request, caller, stoppingToken).ConfigureAwait(false);
                }
                catch (JsonException)
                {
                    response = LocalResponse.Failure(LocalChannelErrors.InvalidRequest, "Contenu de requête invalide.");
                }
                catch (Exception exception) when (exception is not OperationCanceledException and not OutOfMemoryException)
                {
                    _onError?.Invoke(exception);
                    response = LocalResponse.Failure(LocalChannelErrors.Internal, $"Erreur interne du service ({exception.GetType().Name}).");
                }
            }

            await MessageFraming.WriteAsync(pipe, response, LocalChannelJson.Default.LocalResponse, stoppingToken).ConfigureAwait(false);
        }
    }
}
