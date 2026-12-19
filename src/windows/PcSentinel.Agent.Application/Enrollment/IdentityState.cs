using PcSentinel.Agent.Domain.Identity;

namespace PcSentinel.Agent.Application.Enrollment;

/// <summary>Installation courante, partagée par la livraison, le planificateur et l'interface locale. Sûr en accès concurrent.</summary>
public sealed class IdentityState
{
    /// <summary>Code renvoyé par le serveur pour une installation révoquée (E4).</summary>
    public const string RevokedCode = "AGENT_REVOKED";

    private readonly IIdentityStore _store;
    private readonly Lock _gate = new();
    private InstallationRecord? _current;

    /// <summary>Crée l'état.</summary>
    /// <param name="store">Stockage de l'identité.</param>
    public IdentityState(IIdentityStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
    }

    /// <summary>Déclenché après chaque changement d'installation ou d'état.</summary>
    public event EventHandler? Changed;

    /// <summary>Installation courante.</summary>
    public InstallationRecord? Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    /// <summary>Indique si une installation active existe.</summary>
    public bool IsActive => Current?.Status == InstallationStatus.Active;

    /// <summary>Charge l'installation enregistrée (au démarrage).</summary>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Tâche de lecture.</returns>
    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        Set(await _store.GetCurrentAsync(cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Remplace l'installation courante.</summary>
    /// <param name="installation">Installation, ou <see langword="null"/>.</param>
    public void Set(InstallationRecord? installation)
    {
        lock (_gate)
        {
            _current = installation;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Enregistre la révocation signalée par le serveur ; sans effet si l'installation n'est pas active.</summary>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns><see langword="true"/> si l'installation vient d'être révoquée.</returns>
    public async Task<bool> ReportRevokedAsync(CancellationToken cancellationToken)
    {
        var current = Current;
        if (current is not { Status: InstallationStatus.Active })
        {
            return false;
        }

        await _store.MarkRevokedAsync(current.Id, CancellationToken.None).ConfigureAwait(false);
        Set(current with { Status = InstallationStatus.Revoked });
        return true;
    }
}
