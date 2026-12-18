using System.Globalization;
using PcSentinel.Agent.Application.Inventory;
using PcSentinel.Agent.Domain.Inventory;

namespace PcSentinel.Agent.Infrastructure.Storage;

/// <summary>Dernier inventaire mis en file, conservé dans la table <c>inventaire_envoye</c> (D2).</summary>
public sealed class SqliteInventoryStateStore : IInventoryStateStore
{
    private readonly AgentDatabase _database;
    private readonly string _installationId;

    /// <summary>Crée le stockage.</summary>
    /// <param name="database">Base initialisée.</param>
    /// <param name="installationId">Installation active.</param>
    public SqliteInventoryStateStore(AgentDatabase database, Guid installationId)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
        _installationId = installationId.ToString("D", CultureInfo.InvariantCulture);
    }

    /// <inheritdoc />
    public async Task<InventoryQueueState?> ReadAsync(CancellationToken cancellationToken)
    {
        return await _database.GuardAsync(async () =>
        {
            await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT empreinte, mis_en_file_le FROM inventaire_envoye WHERE installation_id = $installation;";
            command.Parameters.AddWithValue("$installation", _installationId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            return await reader.ReadAsync(cancellationToken).ConfigureAwait(false)
                ? new InventoryQueueState(reader.GetString(0), DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(1)))
                : null;
        }).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task WriteAsync(InventoryQueueState state, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(state);
        await _database.GuardAsync(async () =>
        {
            await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO inventaire_envoye (installation_id, empreinte, mis_en_file_le)
                VALUES ($installation, $fingerprint, $queuedAt)
                ON CONFLICT (installation_id) DO UPDATE SET empreinte = excluded.empreinte, mis_en_file_le = excluded.mis_en_file_le;
                """;
            command.Parameters.AddWithValue("$installation", _installationId);
            command.Parameters.AddWithValue("$fingerprint", state.Fingerprint);
            command.Parameters.AddWithValue("$queuedAt", state.QueuedAt.ToUnixTimeMilliseconds());
            return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }
}
