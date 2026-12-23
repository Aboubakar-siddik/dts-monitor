using System.Diagnostics;
using System.IO.Pipes;
using System.Management;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;

namespace PcSentinel.Windows.LocalChannel;

/// <summary>
/// Client du canal local. Avant tout échange, il vérifie que le canal appartient bien au processus du service
/// Windows attendu (identifiant de processus déclaré par le gestionnaire de services), ce qui empêche un autre
/// programme de se faire passer pour le service.
/// </summary>
public sealed partial class LocalChannelClient : IAsyncDisposable
{
    private readonly NamedPipeClientStream _pipe;
    private readonly SemaphoreSlim _exclusive = new(1, 1);

    private LocalChannelClient(NamedPipeClientStream pipe)
    {
        _pipe = pipe;
    }

    /// <summary>Se connecte au service.</summary>
    /// <param name="expectedServiceName">Service Windows propriétaire attendu ; <see langword="null"/> pour un service lancé en console (développement).</param>
    /// <param name="timeout">Délai de connexion.</param>
    /// <param name="pipeName">Nom du canal.</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Client connecté.</returns>
    /// <exception cref="LocalChannelException">Service absent ou non reconnu.</exception>
    public static async Task<LocalChannelClient> ConnectAsync(string? expectedServiceName, TimeSpan timeout, string pipeName = LocalChannelProtocol.PipeName, CancellationToken cancellationToken = default)
    {
        var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        try
        {
            await pipe.ConnectAsync(timeout, cancellationToken).ConfigureAwait(false);
            if (expectedServiceName is not null)
            {
                VerifyServer(pipe, expectedServiceName);
            }

            return new LocalChannelClient(pipe);
        }
        catch (TimeoutException exception)
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw new LocalChannelException("Le service PC Sentinel Agent ne répond pas (arrêté ou non installé).", exception);
        }
        catch
        {
            await pipe.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Envoie une requête et attend la réponse.</summary>
    /// <param name="type">Type de requête.</param>
    /// <param name="payload">Contenu éventuel.</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Réponse du service.</returns>
    public async Task<LocalResponse> SendAsync(string type, JsonElement? payload = null, CancellationToken cancellationToken = default)
    {
        await _exclusive.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await MessageFraming.WriteAsync(_pipe, new LocalRequest(LocalChannelProtocol.Version, type, payload), LocalChannelJson.Default.LocalRequest, cancellationToken).ConfigureAwait(false);
            return await MessageFraming.ReadAsync(_pipe, LocalChannelJson.Default.LocalResponse, cancellationToken).ConfigureAwait(false)
                ?? throw new LocalChannelException("Le service a fermé le canal.");
        }
        catch (IOException exception)
        {
            throw new LocalChannelException("Connexion au service interrompue.", exception);
        }
        finally
        {
            _exclusive.Release();
        }
    }

    /// <summary>Lit l'état du poste.</summary>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>État.</returns>
    public async Task<AgentStatusView> GetStatusAsync(CancellationToken cancellationToken = default) =>
        Read(await SendAsync(LocalChannelProtocol.GetStatus, cancellationToken: cancellationToken).ConfigureAwait(false), LocalChannelJson.Default.AgentStatusView);

    /// <summary>Vérifie un serveur avant la saisie du code (administrateur).</summary>
    /// <param name="request">Serveur.</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Résultat.</returns>
    public async Task<EnrollmentReply> CheckServerAsync(ServerCheckRequest request, CancellationToken cancellationToken = default) =>
        Read(await SendAsync(LocalChannelProtocol.CheckServer, JsonSerializer.SerializeToElement(request, LocalChannelJson.Default.ServerCheckRequest), cancellationToken).ConfigureAwait(false), LocalChannelJson.Default.EnrollmentReply);

    /// <summary>Enrôle le poste (administrateur).</summary>
    /// <param name="request">Adresse, empreinte et code.</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Résultat.</returns>
    public async Task<EnrollmentReply> EnrollAsync(EnrollmentStartRequest request, CancellationToken cancellationToken = default) =>
        Read(await SendAsync(LocalChannelProtocol.StartEnrollment, JsonSerializer.SerializeToElement(request, LocalChannelJson.Default.EnrollmentStartRequest), cancellationToken).ConfigureAwait(false), LocalChannelJson.Default.EnrollmentReply);

    /// <summary>Lit les mesures récentes du poste.</summary>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Mesures récentes.</returns>
    public async Task<MeasurementsView> GetMeasurementsAsync(CancellationToken cancellationToken = default) =>
        Read(await SendAsync(LocalChannelProtocol.GetMeasurements, cancellationToken: cancellationToken).ConfigureAwait(false), LocalChannelJson.Default.MeasurementsView);

    /// <summary>Reprend la demande d'enrôlement en attente (administrateur).</summary>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Résultat.</returns>
    public async Task<EnrollmentReply> ResumeEnrollmentAsync(CancellationToken cancellationToken = default) =>
        Read(await SendAsync(LocalChannelProtocol.ResumeEnrollment, cancellationToken: cancellationToken).ConfigureAwait(false), LocalChannelJson.Default.EnrollmentReply);

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        await _pipe.DisposeAsync().ConfigureAwait(false);
        _exclusive.Dispose();
    }

    private static T Read<T>(LocalResponse response, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
    {
        if (!response.Ok || response.Payload is not { } payload)
        {
            throw new LocalChannelRefusedException(response.Error ?? LocalChannelErrors.Internal, response.Message ?? "Requête refusée.");
        }

        return payload.Deserialize(type) ?? throw new LocalChannelException("Réponse vide.");
    }

    private static void VerifyServer(NamedPipeClientStream pipe, string serviceName)
    {
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var serverProcessId))
        {
            throw new LocalChannelException("Impossible d'identifier le processus du canal local.");
        }

        var servicePid = QueryServiceProcessId(serviceName);
        if (servicePid is null || servicePid.Value != serverProcessId)
        {
            throw new LocalChannelException("Le canal local n'appartient pas au service PC Sentinel Agent : connexion refusée.");
        }
    }

    private static uint? QueryServiceProcessId(string serviceName)
    {
        using var searcher = new ManagementObjectSearcher("root\\cimv2", $"SELECT ProcessId FROM Win32_Service WHERE Name = '{serviceName.Replace("'", string.Empty, StringComparison.Ordinal)}'");
        foreach (var service in searcher.Get())
        {
            using (service)
            {
                return service["ProcessId"] is uint pid && pid != 0 ? pid : null;
            }
        }

        return null;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeServerProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint serverProcessId);
}

/// <summary>Requête refusée par le service (droits, état ou contenu).</summary>
public sealed class LocalChannelRefusedException : Exception
{
    /// <summary>Crée l'exception.</summary>
    public LocalChannelRefusedException()
    {
        Error = LocalChannelErrors.Internal;
    }

    /// <summary>Crée l'exception.</summary>
    /// <param name="message">Message.</param>
    public LocalChannelRefusedException(string message)
        : base(message)
    {
        Error = LocalChannelErrors.Internal;
    }

    /// <summary>Crée l'exception.</summary>
    /// <param name="message">Message.</param>
    /// <param name="innerException">Cause.</param>
    public LocalChannelRefusedException(string message, Exception innerException)
        : base(message, innerException)
    {
        Error = LocalChannelErrors.Internal;
    }

    /// <summary>Crée l'exception avec son code.</summary>
    /// <param name="error">Code (<see cref="LocalChannelErrors"/>).</param>
    /// <param name="message">Message.</param>
    public LocalChannelRefusedException(string error, string message)
        : base(message)
    {
        Error = error;
    }

    /// <summary>Code d'erreur.</summary>
    public string Error { get; }
}
