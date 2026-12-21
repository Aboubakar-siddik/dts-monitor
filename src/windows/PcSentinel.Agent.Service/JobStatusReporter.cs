using PcSentinel.Agent.Application.Hosting;
using PcSentinel.Agent.Application.Scheduling;

namespace PcSentinel.Agent.Service;

/// <summary>
/// Inscrit l'activité des travaux dans le journal Windows sans le saturer : chaque échec ou anomalie nouvelle est
/// signalé une fois, le retour à la normale aussi, et un résumé est écrit toutes les heures.
/// </summary>
internal sealed partial class JobStatusReporter(AgentSupervisor supervisor, TimeProvider timeProvider, ILogger<JobStatusReporter> logger)
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan SummaryInterval = TimeSpan.FromHours(1);
    private readonly Dictionary<string, string> _lastProblem = new(StringComparer.Ordinal);

    public async Task RunAsync(CancellationToken stoppingToken)
    {
        var nextSummary = timeProvider.GetUtcNow() + TimeSpan.FromMinutes(2);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(PollInterval, timeProvider, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            var statuses = supervisor.CurrentScheduler?.GetStatus() ?? [];
            foreach (var status in statuses)
            {
                Inspect(status);
            }

            if (timeProvider.GetUtcNow() >= nextSummary && statuses.Count > 0)
            {
                nextSummary = timeProvider.GetUtcNow() + SummaryInterval;
                var summary = string.Join(Environment.NewLine, statuses.Select(Describe));
                LogSummary(logger, summary);
            }
        }
    }

    internal static string Describe(JobStatus status) =>
        $"{status.Name} : {status.LastOutcome}, {status.RunCount} exécution(s), prochaine dans {status.NextRunIn.TotalSeconds:0} s"
        + (status.SkippedCount > 0 ? $", {status.SkippedCount} ignorée(s)" : string.Empty)
        + (status.IsOverdue ? ", EN DÉPASSEMENT" : string.Empty)
        + (status.LastDetail is null ? string.Empty : $" — {status.LastDetail}");

    private void Inspect(JobStatus status)
    {
        string? problem = status switch
        {
            { IsOverdue: true } => "Exécution en dépassement de son délai maximal.",
            { LastOutcome: JobOutcome.Failed or JobOutcome.TimedOut } => status.LastDetail,
            { LastWarnings.Count: > 0 } => string.Join(" ; ", status.LastWarnings),
            _ => null,
        };

        _lastProblem.TryGetValue(status.Name, out var previous);
        if (problem is not null && problem != previous)
        {
            LogProblem(logger, status.Name, problem);
            _lastProblem[status.Name] = problem;
        }
        else if (problem is null && previous is not null)
        {
            LogRecovered(logger, status.Name, status.LastDetail ?? "exécution réussie");
            _lastProblem.Remove(status.Name);
        }
    }

    [LoggerMessage(EventId = 30, Level = LogLevel.Warning, Message = "Travail {Job} : {Problem}")]
    private static partial void LogProblem(ILogger logger, string job, string problem);

    [LoggerMessage(EventId = 31, Level = LogLevel.Information, Message = "Travail {Job} rétabli : {Detail}")]
    private static partial void LogRecovered(ILogger logger, string job, string detail);

    [LoggerMessage(EventId = 32, Level = LogLevel.Information, Message = "État des travaux :\n{Summary}")]
    private static partial void LogSummary(ILogger logger, string summary);
}
