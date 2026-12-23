using Microsoft.Extensions.Options;
using PcSentinel.Agent.Application.Collection;
using PcSentinel.Agent.Application.Enrollment;
using PcSentinel.Agent.Application.Hosting;
using PcSentinel.Agent.Application.Scheduling;
using PcSentinel.Agent.Infrastructure.Identity;
using PcSentinel.Agent.Infrastructure.Storage;
using PcSentinel.Agent.Infrastructure.Transport;

namespace PcSentinel.Agent.Service;

/// <summary>
/// Cœur du service : initialise la base, exécute l'autodiagnostic, charge l'identité puis supervise les travaux
/// jusqu'à l'arrêt. Une base illisible ou un dossier non protégeable arrête la collecte et le signale, sans
/// modifier les données.
/// </summary>
internal sealed partial class AgentWorker(IOptions<AgentOptions> options, AgentRuntimeHolder holder, TimeProvider timeProvider, ILoggerFactory loggerFactory) : BackgroundService
{
    private readonly ILogger _logger = loggerFactory.CreateLogger<AgentWorker>();

    /// <summary>Superviseur en cours, pour les diagnostics (canal local en tâche 4.10).</summary>
    public AgentSupervisor? Supervisor { get; private set; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var directory = options.Value.DataDirectory ?? AgentDataDirectory.DefaultPath;
        var account = Environment.UserDomainName + "\\" + Environment.UserName;
        LogStarting(_logger, AgentOptions.Version, account, directory);

        var database = new AgentDatabase(directory);
        int schemaVersion;
        try
        {
            schemaVersion = await database.InitializeAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (AgentStoreException exception)
        {
            var failure = exception.Failure.ToString();
            holder.StorageProblem = $"Stockage local indisponible ({failure}) : {exception.Message}";
            LogStoreUnavailable(_logger, failure, exception.Message);
            return;
        }

        var selfCheck = await AgentSelfCheck.RunAsync(database, schemaVersion, timeProvider, stoppingToken).ConfigureAwait(false);
        foreach (var item in selfCheck)
        {
            if (item.Succeeded)
            {
                LogCheckPassed(_logger, item.Name, item.Detail);
            }
            else
            {
                LogCheckFailed(_logger, item.Name, item.Detail);
            }
        }

        var identityStore = new SqliteIdentityStore(database);
        var identity = new IdentityState(identityStore);
        await identity.LoadAsync(stoppingToken).ConfigureAwait(false);
        var loaded = DescribeIdentity(identity);
        LogIdentity(_logger, loaded);

        var policy = new CollectionPolicyHolder();
        var keys = new CngMachineKeyStore();
        using var certificates = new InstallationCertificateSource(identity);
        using var enrollment = new EnrollmentService(new EdgeEnrollmentHttpClient(AgentOptions.Version, timeProvider), keys, identityStore, identity, policy, timeProvider);
        var recent = new RecentMeasurements(timeProvider);
        var factory = new AgentSessionFactory(database, identity, policy, enrollment, identityStore, keys, certificates, timeProvider, recent);
        Supervisor = new AgentSupervisor(identity, policy, factory, timeProvider);
        holder.Runtime = new AgentRuntime(database, identityStore, identity, policy, enrollment, Supervisor, selfCheck, recent);
        identity.Changed += (_, _) =>
        {
            var state = DescribeIdentity(identity);
            LogIdentity(_logger, state);
        };

        var reporter = new JobStatusReporter(Supervisor, timeProvider, loggerFactory.CreateLogger<JobStatusReporter>());
        await Task.WhenAll(Supervisor.RunAsync(stoppingToken), reporter.RunAsync(stoppingToken)).ConfigureAwait(false);
        LogStopped(_logger);
    }

    private static string DescribeIdentity(IdentityState identity) =>
        identity.Current is { } current
            ? $"installation {current.Id} ({current.Status}), certificat valide jusqu'au {current.CertificateExpiresAt:yyyy-MM-dd}"
            : "agent non enrôlé";

    [LoggerMessage(EventId = 1, Level = LogLevel.Information, Message = "PC Sentinel Agent {Version} : démarrage sous le compte {Account}, données dans {Directory}.")]
    private static partial void LogStarting(ILogger logger, string version, string account, string directory);

    [LoggerMessage(EventId = 2, Level = LogLevel.Information, Message = "PC Sentinel Agent : travaux arrêtés proprement.")]
    private static partial void LogStopped(ILogger logger);

    [LoggerMessage(EventId = 3, Level = LogLevel.Critical, Message = "Stockage local indisponible ({Failure}) : collecte arrêtée, données laissées intactes. {Detail}")]
    private static partial void LogStoreUnavailable(ILogger logger, string failure, string detail);

    [LoggerMessage(EventId = 10, Level = LogLevel.Information, Message = "Autodiagnostic — {Check} : {Detail}")]
    private static partial void LogCheckPassed(ILogger logger, string check, string detail);

    [LoggerMessage(EventId = 11, Level = LogLevel.Warning, Message = "Autodiagnostic — {Check} en échec : {Detail}")]
    private static partial void LogCheckFailed(ILogger logger, string check, string detail);

    [LoggerMessage(EventId = 20, Level = LogLevel.Information, Message = "Identité : {State}.")]
    private static partial void LogIdentity(ILogger logger, string state);
}
