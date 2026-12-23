using System.Text.Json;
using PcSentinel.Agent.Application.Collection;
using PcSentinel.Agent.Application.Enrollment;
using PcSentinel.Agent.Domain.Identity;
using PcSentinel.Agent.Domain.Observations;
using PcSentinel.Agent.Domain.Policies;
using PcSentinel.Agent.Infrastructure.Storage;
using PcSentinel.Windows.LocalChannel;

namespace PcSentinel.Agent.Service;

/// <summary>
/// Requêtes de l'interface : lecture de l'état pour tout utilisateur de la machine ; vérification du serveur et
/// enrôlement réservés à un administrateur en session élevée. Les droits sont contrôlés ici, à chaque requête,
/// à partir de l'identité Windows établie par le service, même si l'interface est contournée.
/// </summary>
internal sealed class AgentLocalChannelHandler(AgentRuntimeHolder holder, TimeProvider timeProvider)
{
    public async Task<LocalResponse> HandleAsync(LocalRequest request, CallerIdentity caller, CancellationToken cancellationToken)
    {
        switch (request.Type)
        {
            case LocalChannelProtocol.GetStatus:
                return LocalResponse.Success(await BuildStatusAsync(caller, cancellationToken).ConfigureAwait(false));
            case LocalChannelProtocol.GetMeasurements:
                // Mesures du poste (processeur, mémoire, réseau, espace libre) : non confidentielles, lisibles par tout utilisateur.
                return LocalResponse.Success(BuildMeasurements(holder.Runtime?.Recent));
            case LocalChannelProtocol.CheckServer:
            case LocalChannelProtocol.StartEnrollment:
            case LocalChannelProtocol.ResumeEnrollment:
                if (!caller.IsAdministrator)
                {
                    return LocalResponse.Failure(LocalChannelErrors.Forbidden, "Opération réservée aux administrateurs : ouvrez l'interface en tant qu'administrateur.");
                }

                if (holder.Runtime is not { } runtime)
                {
                    return LocalResponse.Failure(LocalChannelErrors.Unavailable, holder.StorageProblem ?? "Service en cours de démarrage.");
                }

                return await HandleEnrollmentAsync(runtime, request, cancellationToken).ConfigureAwait(false);
            default:
                return LocalResponse.Failure(LocalChannelErrors.UnknownType, $"Requête inconnue : {request.Type}.");
        }
    }

    private static async Task<LocalResponse> HandleEnrollmentAsync(AgentRuntime runtime, LocalRequest request, CancellationToken cancellationToken)
    {
        if (request.Type == LocalChannelProtocol.ResumeEnrollment)
        {
            var resumed = await runtime.Enrollment.ResumePendingAsync(cancellationToken).ConfigureAwait(false);
            return LocalResponse.Success(resumed is null
                ? new EnrollmentReply("NothingPending", "Aucune demande d'enrôlement en attente.")
                : ToReply(resumed));
        }

        string address;
        string fingerprint;
        string? code = null;
        if (request.Type == LocalChannelProtocol.CheckServer)
        {
            var check = request.Payload?.Deserialize(LocalChannelJson.Default.ServerCheckRequest);
            if (check is null)
            {
                return LocalResponse.Failure(LocalChannelErrors.InvalidRequest, "Adresse et empreinte attendues.");
            }

            (address, fingerprint) = (check.Address, check.Fingerprint);
        }
        else
        {
            var start = request.Payload?.Deserialize(LocalChannelJson.Default.EnrollmentStartRequest);
            if (start is null || string.IsNullOrWhiteSpace(start.Code) || start.Code.Length > 512)
            {
                return LocalResponse.Failure(LocalChannelErrors.InvalidRequest, "Adresse, empreinte et code d'invitation (1 à 512 caractères) attendus.");
            }

            (address, fingerprint, code) = (start.Address, start.Fingerprint, start.Code.Trim());
        }

        if (!EdgeAddress.TryParse(address, out var edge, out var addressError))
        {
            return LocalResponse.Failure(LocalChannelErrors.InvalidRequest, $"Adresse du serveur refusée : {addressError}");
        }

        if (!TrustFingerprint.TryParse(fingerprint, out var trust))
        {
            return LocalResponse.Failure(LocalChannelErrors.InvalidRequest, "Empreinte invalide : 64 caractères hexadécimaux attendus (SHA-256).");
        }

        var result = code is null
            ? await runtime.Enrollment.CheckServerAsync(edge!, trust, cancellationToken).ConfigureAwait(false)
            : await runtime.Enrollment.EnrollAsync(edge!, trust, code, cancellationToken).ConfigureAwait(false);
        return LocalResponse.Success(ToReply(result));
    }

    private static EnrollmentReply ToReply(EnrollmentResult result) => new(result.Kind.ToString(), result.Message, result.Code);

    private async Task<AgentStatusView> BuildStatusAsync(CallerIdentity caller, CancellationToken cancellationToken)
    {
        var runtime = holder.Runtime;
        if (runtime is null)
        {
            var policy = CollectionPolicy.LocalDefault;
            return new AgentStatusView(AgentOptions.Version, holder.StartedAt, holder.StorageProblem ?? "Service en cours de démarrage.", caller, null, null, View(policy), null, [], []);
        }

        var installation = runtime.Identity.Current;
        var pending = await runtime.IdentityStore.GetPendingAsync(cancellationToken).ConfigureAwait(false);
        OutboxView? outbox = null;
        if (installation is not null)
        {
            var store = new SqliteBatchOutbox(runtime.Database, installation.Id, new DpapiContentProtector(), timeProvider);
            var usage = await store.GetUsageAsync(cancellationToken).ConfigureAwait(false);
            var progress = await store.GetProgressAsync(cancellationToken).ConfigureAwait(false);
            outbox = new OutboxView(usage.PendingCount, usage.IsolatedCount, Math.Round(usage.FillRatio * 100, 1), usage.Level.ToString(), progress?.State, progress?.ConfirmedAt, progress?.MissingSince);
        }

        var jobs = (runtime.Supervisor.CurrentScheduler?.GetStatus() ?? [])
            .Select(job => new JobView(job.Name, job.LastOutcome.ToString(), job.LastDetail, job.LastWarnings, (int)job.NextRunIn.TotalSeconds, job.RunCount, job.IsOverdue))
            .ToArray();

        return new AgentStatusView(
            AgentOptions.Version,
            holder.StartedAt,
            null,
            caller,
            installation is null ? null : new InstallationView(installation.Id, installation.Status.ToString(), installation.Address.ToString(), installation.Key.Protection.ToString(), installation.CertificateExpiresAt),
            pending is null ? null : new PendingEnrollmentView(pending.RequestId, pending.Address.ToString(), pending.CreatedAt),
            View(runtime.Policy.Current),
            outbox,
            jobs,
            runtime.SelfCheck.Select(item => new SelfCheckView(item.Name, item.Succeeded, item.Detail)).ToArray());
    }

    /// <summary>Mesures récentes au format du canal local ; vide tant que la collecte n'a pas commencé.</summary>
    internal static MeasurementsView BuildMeasurements(RecentMeasurements? recent)
    {
        if (recent is null)
        {
            return new MeasurementsView(null, []);
        }

        var series = recent.Snapshot()
            .Select(item => new MeasurementSeriesView(
                MetricName(item.Latest.Metric),
                item.Latest.Component,
                UnitName(item.Latest.Unit),
                QualityName(item.Latest.Quality),
                item.Latest.Value,
                item.Latest.MeasuredAt,
                item.History.Select(point => new MeasurementPointView(point.Minute, point.Value)).ToArray()))
            .ToArray();
        return new MeasurementsView(recent.CollectingSince, series);
    }

    private static string MetricName(Metric metric) => metric switch
    {
        Metric.CpuUsage => "cpu.usage",
        Metric.MemoryUsed => "memory.used",
        Metric.MemoryAvailable => "memory.available",
        Metric.VolumeFree => "volume.free",
        Metric.NetworkReceived => "network.rx",
        Metric.NetworkSent => "network.tx",
        Metric.GpuUsage => "gpu.usage",
        Metric.Temperature => "temperature",
        _ => metric.ToString(),
    };

    private static string UnitName(MeasurementUnit unit) => unit switch
    {
        MeasurementUnit.Percent => "percent",
        MeasurementUnit.Bytes => "bytes",
        MeasurementUnit.BytesPerSecond => "bytesPerSecond",
        MeasurementUnit.Celsius => "celsius",
        _ => unit.ToString(),
    };

    private static string QualityName(ObservationQuality quality) => quality switch
    {
        ObservationQuality.Valid => "valid",
        ObservationQuality.Unsupported => "unsupported",
        ObservationQuality.Denied => "denied",
        ObservationQuality.Error => "error",
        ObservationQuality.Disabled => "disabled",
        ObservationQuality.Stale => "stale",
        ObservationQuality.Warming => "warming",
        _ => quality.ToString(),
    };

    private static PolicyView View(CollectionPolicy policy) =>
        new(policy.Revision, (int)policy.Heartbeat.TotalSeconds, (int)policy.Sample.TotalSeconds, (int)policy.Inventory.TotalHours);
}
