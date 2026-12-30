using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Time.Testing;
using DtsMonitor.Agent.Domain.Batches;
using DtsMonitor.Agent.Domain.Observations;
using DtsMonitor.Agent.Infrastructure.Storage;

namespace DtsMonitor.Agent.Infrastructure.Tests;

/// <summary>Base locale temporaire avec une installation active, supprimée après le test.</summary>
internal sealed class StorageFixture : IAsyncDisposable
{
    public static readonly DateTimeOffset Start = new(2026, 12, 18, 8, 0, 0, TimeSpan.Zero);

    private StorageFixture(string directory)
    {
        Directory = directory;
        Database = new AgentDatabase(directory);
    }

    public string Directory { get; }

    public AgentDatabase Database { get; }

    public Guid InstallationId { get; } = Guid.CreateVersion7();

    public FakeTimeProvider Time { get; } = new(Start);

    public static string NewDirectory() =>
        Path.Combine(Path.GetTempPath(), "dts-monitor-tests", Guid.NewGuid().ToString("N"));

    public static async Task<StorageFixture> CreateAsync(bool withInstallation = true)
    {
        var fixture = new StorageFixture(NewDirectory());
        await fixture.Database.InitializeAsync(TestContext.Current.CancellationToken);
        if (withInstallation)
        {
            await fixture.ExecuteAsync(
                "INSERT INTO installation (id, org_ref, edge_ref, bien_ref, adresse, cle_ref, statut, cree_le) " +
                "VALUES ($id, $ref, $ref, $ref, 'https://edge.test:8443', 'cle-test', 'active', 0);",
                ("$id", fixture.InstallationId.ToString()),
                ("$ref", Guid.NewGuid().ToString()));
        }

        return fixture;
    }

    public SqliteBatchOutbox Outbox(OutboxQuota? quota = null, AgentDatabase? database = null) =>
        new(database ?? Database, InstallationId, new DpapiContentProtector(), Time, quota);

    public static BatchDraft[] Measurements(int batches, int observationsPerBatch = 3) =>
        Enumerable.Range(0, batches)
            .SelectMany(_ => BatchDraft.ForMeasurements(
                Enumerable.Range(0, observationsPerBatch)
                    .Select(index => Observation.Valid(Metric.CpuUsage, $"cpu{index}", Start, 25))))
            .ToArray();

    public async Task<object?> ScalarAsync(string sql, params (string Name, object Value)[] parameters)
    {
        await using var connection = await Database.OpenAsync(TestContext.Current.CancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return await command.ExecuteScalarAsync(TestContext.Current.CancellationToken);
    }

    public async Task ExecuteAsync(string sql, params (string Name, object Value)[] parameters) =>
        await ScalarAsync(sql, parameters);

    public async ValueTask DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            System.IO.Directory.Delete(Directory, recursive: true);
        }
        catch (IOException)
        {
            // Nettoyage au mieux : un fichier encore ouvert sera supprimé avec le dossier temporaire du système.
        }

        await Task.CompletedTask;
    }
}
