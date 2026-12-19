using PcSentinel.Agent.Application.Delivery;
using PcSentinel.Agent.Application.Scheduling;
using PcSentinel.Agent.Domain.Identity;
using PcSentinel.Agent.Domain.Policies;
using PcSentinel.Contracts.Agent;

namespace PcSentinel.Agent.Application.Enrollment;

/// <summary>
/// Travail d'identité : reprend une demande d'enrôlement dont la réponse a été perdue, puis renouvelle le certificat
/// avec une nouvelle clé à partir de 45 jours avant l'échéance (E2). L'ancienne clé n'est supprimée qu'après
/// l'enregistrement du nouveau certificat.
/// </summary>
public sealed class IdentityJob : IScheduledJob
{
    /// <summary>Nom du travail.</summary>
    public const string JobName = "identity";

    /// <summary>Intervalle de vérification.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

    private readonly EnrollmentService _enrollment;
    private readonly IdentityState _identity;
    private readonly IMachineKeyStore _keys;
    private readonly IIdentityStore _store;
    private readonly IEdgeAgentClient _client;
    private readonly TimeProvider _timeProvider;

    /// <summary>Crée le travail.</summary>
    /// <param name="enrollment">Service d'enrôlement (reprise).</param>
    /// <param name="identity">Installation courante.</param>
    /// <param name="keys">Magasin de clés.</param>
    /// <param name="store">Stockage de l'identité.</param>
    /// <param name="client">Client mTLS du serveur local.</param>
    /// <param name="timeProvider">Horloge.</param>
    public IdentityJob(EnrollmentService enrollment, IdentityState identity, IMachineKeyStore keys, IIdentityStore store, IEdgeAgentClient client, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(enrollment);
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(keys);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _enrollment = enrollment;
        _identity = identity;
        _keys = keys;
        _store = store;
        _client = client;
        _timeProvider = timeProvider;
    }

    /// <inheritdoc />
    public string Name => JobName;

    /// <inheritdoc />
    public TimeSpan Timeout => TimeSpan.FromMinutes(2);

    /// <inheritdoc />
    public TimeSpan IntervalFor(CollectionPolicy policy) => Interval;

    /// <inheritdoc />
    public async Task<JobRunReport> ExecuteAsync(CancellationToken cancellationToken)
    {
        var warnings = new List<string>();
        var resumed = await _enrollment.ResumePendingAsync(cancellationToken).ConfigureAwait(false);
        if (resumed is not null)
        {
            warnings.Add($"Demande d'enrôlement : {resumed.Message}");
        }

        var current = _identity.Current;
        if (current is not { Status: InstallationStatus.Active })
        {
            return new JobRunReport(current is null ? "Agent non enrôlé." : "Installation révoquée : réenrôlement nécessaire.", warnings);
        }

        var now = _timeProvider.GetUtcNow().ToUniversalTime();
        if (!IdentityRules.IsRenewalDue(current.CertificateExpiresAt, now))
        {
            return new JobRunReport($"Certificat valide jusqu'au {current.CertificateExpiresAt:yyyy-MM-dd} (UTC).", warnings);
        }

        var newKey = _keys.CreateKey();
        try
        {
            var request = new RenewalRequestDto { CertificateRequest = _keys.CreateCertificateRequest(newKey, current.Id) };
            var response = await _client.RenewCertificateAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.Value is not { } renewed)
            {
                _keys.Delete(newKey);
                if (response.Failure is { } failure && DeliveryJob.IsRevocation(failure))
                {
                    await _identity.ReportRevokedAsync(cancellationToken).ConfigureAwait(false);
                    return new JobRunReport("Installation révoquée par le serveur : réenrôlement nécessaire.", warnings);
                }

                warnings.Add($"Renouvellement non obtenu : {response.Failure?.Describe()}.");
                var expired = now >= current.CertificateExpiresAt;
                return new JobRunReport(
                    expired ? "Certificat expiré : réenrôlement nécessaire si le renouvellement reste impossible." : "Renouvellement à retenter ; l'ancien certificat reste valide.",
                    warnings);
            }

            var info = _keys.InspectCertificate(newKey, renewed.Certificate);
            await _store.ReplaceCertificateAsync(current.Id, newKey, renewed.Certificate, info.NotAfter, CancellationToken.None).ConfigureAwait(false);
            _identity.Set(current with { Key = newKey, CertificatePem = renewed.Certificate, CertificateExpiresAt = info.NotAfter });
            _keys.Delete(current.Key);
            return new JobRunReport($"Certificat renouvelé avec une nouvelle clé, valide jusqu'au {info.NotAfter:yyyy-MM-dd} (UTC).", warnings);
        }
        catch (CertificateMismatchException exception)
        {
            _keys.Delete(newKey);
            warnings.Add(exception.Message);
            return new JobRunReport("Certificat renouvelé refusé : il ne correspond pas à la nouvelle clé.", warnings);
        }
    }
}
