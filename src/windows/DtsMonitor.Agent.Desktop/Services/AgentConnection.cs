using DtsMonitor.Windows.LocalChannel;

namespace DtsMonitor.Agent.Desktop.Services;

/// <summary>Accès au service de l'agent ; l'interface ne lit jamais la base ni les clés elle-même.</summary>
internal interface IAgentConnection
{
    Task<AgentStatusView> GetStatusAsync(CancellationToken cancellationToken);

    Task<MeasurementsView> GetMeasurementsAsync(CancellationToken cancellationToken);

    Task<EnrollmentReply> CheckServerAsync(string address, string fingerprint, CancellationToken cancellationToken);

    Task<EnrollmentReply> EnrollAsync(string address, string fingerprint, string code, CancellationToken cancellationToken);

    Task<EnrollmentReply> ResumeAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Connexion par le canal local, ouverte à chaque opération : l'interface se rétablit d'elle-même après un
/// redémarrage du service. Le service propriétaire du canal est vérifié, sauf en mode développement.
/// </summary>
internal sealed class PipeAgentConnection(string? expectedServiceName) : IAgentConnection
{
    /// <summary>Nom du service Windows de l'agent.</summary>
    public const string ServiceName = "DtsMonitorAgent";

    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(3);

    public Task<AgentStatusView> GetStatusAsync(CancellationToken cancellationToken) =>
        UseAsync(client => client.GetStatusAsync(cancellationToken), cancellationToken);

    public Task<MeasurementsView> GetMeasurementsAsync(CancellationToken cancellationToken) =>
        UseAsync(client => client.GetMeasurementsAsync(cancellationToken), cancellationToken);

    public Task<EnrollmentReply> CheckServerAsync(string address, string fingerprint, CancellationToken cancellationToken) =>
        UseAsync(client => client.CheckServerAsync(new ServerCheckRequest(address, fingerprint), cancellationToken), cancellationToken);

    public Task<EnrollmentReply> EnrollAsync(string address, string fingerprint, string code, CancellationToken cancellationToken) =>
        UseAsync(client => client.EnrollAsync(new EnrollmentStartRequest(address, fingerprint, code), cancellationToken), cancellationToken);

    public Task<EnrollmentReply> ResumeAsync(CancellationToken cancellationToken) =>
        UseAsync(client => client.ResumeEnrollmentAsync(cancellationToken), cancellationToken);

    private async Task<T> UseAsync<T>(Func<LocalChannelClient, Task<T>> operation, CancellationToken cancellationToken)
    {
        await using var client = await LocalChannelClient.ConnectAsync(expectedServiceName, ConnectTimeout, cancellationToken: cancellationToken).ConfigureAwait(false);
        return await operation(client).ConfigureAwait(false);
    }
}
