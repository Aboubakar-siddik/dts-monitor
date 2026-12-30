using System.Globalization;
using System.Text.Json;
using DtsMonitor.Agent.Application.Scheduling;
using DtsMonitor.Agent.Domain.Policies;
using DtsMonitor.Contracts.Agent;

namespace DtsMonitor.Agent.Infrastructure.Storage;

/// <summary>
/// Dernière politique de collecte valide (table <c>politique</c>) : seule une révision appliquée devient active,
/// et elle est rechargée au démarrage.
/// </summary>
public sealed class SqlitePolicyStore : IPolicyStore
{
    private readonly AgentDatabase _database;
    private readonly string _installationId;
    private readonly TimeProvider _timeProvider;

    /// <summary>Crée le stockage.</summary>
    /// <param name="database">Base initialisée.</param>
    /// <param name="installationId">Installation active.</param>
    /// <param name="timeProvider">Horloge.</param>
    public SqlitePolicyStore(AgentDatabase database, Guid installationId, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(timeProvider);
        _database = database;
        _installationId = installationId.ToString("D", CultureInfo.InvariantCulture);
        _timeProvider = timeProvider;
    }

    /// <summary>Enregistre une politique appliquée et en fait la seule politique active.</summary>
    /// <param name="policy">Politique en vigueur, reçue du serveur (révision ≥ 1).</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Tâche d'écriture.</returns>
    public async Task SaveAppliedAsync(CollectionPolicy policy, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(policy);
        if (policy.IsLocalDefault)
        {
            throw new ArgumentException("La politique locale par défaut n'est pas enregistrée.", nameof(policy));
        }

        var parameters = Serialize(policy);

        await _database.GuardAsync(async () =>
        {
            await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (var deactivate = connection.CreateCommand())
            {
                deactivate.Transaction = (Microsoft.Data.Sqlite.SqliteTransaction)transaction;
                deactivate.CommandText = "UPDATE politique SET active = 0 WHERE installation_id = $installation AND active = 1;";
                deactivate.Parameters.AddWithValue("$installation", _installationId);
                await deactivate.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var upsert = connection.CreateCommand())
            {
                upsert.Transaction = (Microsoft.Data.Sqlite.SqliteTransaction)transaction;
                upsert.CommandText = """
                    INSERT INTO politique (installation_id, version, parametres, appliquee_le, active)
                    VALUES ($installation, $version, $parameters, $appliedAt, 1)
                    ON CONFLICT (installation_id, version) DO UPDATE SET parametres = excluded.parametres, appliquee_le = excluded.appliquee_le, active = 1;
                    """;
                upsert.Parameters.AddWithValue("$installation", _installationId);
                upsert.Parameters.AddWithValue("$version", policy.Revision);
                upsert.Parameters.AddWithValue("$parameters", parameters);
                upsert.Parameters.AddWithValue("$appliedAt", _timeProvider.GetUtcNow().ToUnixTimeMilliseconds());
                await upsert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return 0;
        }).ConfigureAwait(false);
    }

    /// <summary>Paramètres enregistrés d'une politique (format du contrat <c>CollectionPolicy</c>).</summary>
    /// <param name="policy">Politique.</param>
    /// <returns>Document JSON.</returns>
    internal static string Serialize(CollectionPolicy policy) =>
        JsonSerializer.Serialize(
            new CollectionPolicyDto
            {
                Revision = policy.Revision,
                HeartbeatSeconds = (int)policy.Heartbeat.TotalSeconds,
                SampleSeconds = (int)policy.Sample.TotalSeconds,
                InventoryHours = (int)policy.Inventory.TotalHours,
            },
            AgentJsonContext.Default.CollectionPolicyDto);

    /// <summary>Charge la politique active.</summary>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Politique active, ou <see langword="null"/> si aucune n'a été reçue.</returns>
    /// <exception cref="AgentStoreException">Politique enregistrée invalide.</exception>
    public async Task<CollectionPolicy?> LoadActiveAsync(CancellationToken cancellationToken)
    {
        var parameters = await _database.GuardAsync(async () =>
        {
            await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT parametres FROM politique WHERE installation_id = $installation AND active = 1;";
            command.Parameters.AddWithValue("$installation", _installationId);
            return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
        }).ConfigureAwait(false);

        if (parameters is null)
        {
            return null;
        }

        try
        {
            var dto = JsonSerializer.Deserialize(parameters, AgentJsonContext.Default.CollectionPolicyDto)
                ?? throw new JsonException("Politique vide.");
            var decision = CollectionPolicy.LocalDefault.Evaluate(dto.Revision, dto.HeartbeatSeconds, dto.SampleSeconds, dto.InventoryHours);
            return decision.Applied
                ? decision.Effective
                : throw new AgentStoreException(AgentStoreFailure.Unreadable, $"La politique enregistrée est invalide ({decision.RejectionCode}).");
        }
        catch (JsonException exception)
        {
            throw new AgentStoreException(AgentStoreFailure.Unreadable, "La politique enregistrée est illisible.", exception);
        }
    }
}
