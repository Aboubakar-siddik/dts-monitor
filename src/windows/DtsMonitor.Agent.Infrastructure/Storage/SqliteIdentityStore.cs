using System.Globalization;
using Microsoft.Data.Sqlite;
using DtsMonitor.Agent.Application.Enrollment;
using DtsMonitor.Agent.Domain.Identity;
using DtsMonitor.Agent.Domain.Policies;

namespace DtsMonitor.Agent.Infrastructure.Storage;

/// <summary>Identité de l'agent dans les tables <c>installation</c>, <c>demande</c> et <c>politique</c> (schéma version 2).</summary>
public sealed class SqliteIdentityStore : IIdentityStore
{
    private const string InstallationColumns =
        "id, org_ref, edge_ref, bien_ref, adresse, cle_ref, statut, cree_le, empreinte_serveur, certificat, certificat_expire_le";

    private readonly AgentDatabase _database;

    /// <summary>Crée le stockage.</summary>
    /// <param name="database">Base initialisée.</param>
    public SqliteIdentityStore(AgentDatabase database)
    {
        ArgumentNullException.ThrowIfNull(database);
        _database = database;
    }

    /// <inheritdoc />
    public Task<InstallationRecord?> GetCurrentAsync(CancellationToken cancellationToken) =>
        _database.GuardAsync(async () =>
        {
            await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = $"SELECT {InstallationColumns} FROM installation WHERE statut IN ('active', 'revoked') ORDER BY (statut = 'active') DESC, cree_le DESC LIMIT 1;";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            return await reader.ReadAsync(cancellationToken).ConfigureAwait(false) ? ReadInstallation(reader) : null;
        });

    /// <inheritdoc />
    public Task<PendingEnrollment?> GetPendingAsync(CancellationToken cancellationToken) =>
        _database.GuardAsync(async () =>
        {
            await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT id, destination, empreinte_serveur, cle_ref, cree_le FROM demande WHERE statut = 'pending' ORDER BY cree_le DESC LIMIT 1;";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            return new PendingEnrollment(
                Guid.Parse(reader.GetString(0)),
                EdgeAddress.Parse(reader.GetString(1)),
                TrustFingerprint.Parse(reader.GetString(2)),
                KeyReference.Deserialize(reader.GetString(3)),
                DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(4)));
        });

    /// <inheritdoc />
    public async Task SavePendingAsync(PendingEnrollment pending, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pending);
        await ExecuteAsync(
            "INSERT INTO demande (id, destination, cle_ref, statut, cree_le, empreinte_serveur) VALUES ($id, $destination, $key, 'pending', $createdAt, $trust);",
            [
                ("$id", Id(pending.RequestId)),
                ("$destination", pending.Address.ToString()),
                ("$key", pending.Key.Serialize()),
                ("$createdAt", pending.CreatedAt.ToUnixTimeMilliseconds()),
                ("$trust", pending.Trust.Value),
            ],
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task AbandonPendingAsync(Guid requestId, CancellationToken cancellationToken)
    {
        await ExecuteAsync(
            "UPDATE demande SET statut = 'abandoned' WHERE id = $id AND statut = 'pending';",
            [("$id", Id(requestId))],
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task CompleteAsync(Guid requestId, InstallationRecord installation, CollectionPolicy policy, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(installation);
        ArgumentNullException.ThrowIfNull(policy);
        if (installation.Status != InstallationStatus.Active || policy.IsLocalDefault)
        {
            throw new ArgumentException("Seule une installation active avec une politique du serveur peut être enregistrée.", nameof(installation));
        }

        await _database.GuardAsync(async () =>
        {
            await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await RunAsync(connection, transaction, "UPDATE installation SET statut = 'retired' WHERE statut IN ('active', 'revoked');", [], cancellationToken).ConfigureAwait(false);
            await RunAsync(
                connection,
                transaction,
                $"INSERT INTO installation ({InstallationColumns}) VALUES ($id, $org, $edge, $asset, $address, $key, 'active', $createdAt, $trust, $certificate, $expiresAt);",
                [
                    ("$id", Id(installation.Id)),
                    ("$org", Id(installation.OrganizationId)),
                    ("$edge", Id(installation.EdgeId)),
                    ("$asset", Id(installation.AssetId)),
                    ("$address", installation.Address.ToString()),
                    ("$key", installation.Key.Serialize()),
                    ("$createdAt", installation.CreatedAt.ToUnixTimeMilliseconds()),
                    ("$trust", installation.Trust.Value),
                    ("$certificate", installation.CertificatePem),
                    ("$expiresAt", installation.CertificateExpiresAt.ToUnixTimeMilliseconds()),
                ],
                cancellationToken).ConfigureAwait(false);
            var completed = await RunAsync(
                connection,
                transaction,
                "UPDATE demande SET statut = 'completed', installation_id = $installation WHERE id = $id AND statut = 'pending';",
                [("$id", Id(requestId)), ("$installation", Id(installation.Id))],
                cancellationToken).ConfigureAwait(false);
            if (completed != 1)
            {
                throw new InvalidOperationException("La demande d'enrôlement n'est plus en attente.");
            }

            await RunAsync(connection, transaction, "UPDATE politique SET active = 0 WHERE active = 1;", [], cancellationToken).ConfigureAwait(false);
            await RunAsync(
                connection,
                transaction,
                "INSERT INTO politique (installation_id, version, parametres, appliquee_le, active) VALUES ($installation, $version, $parameters, $appliedAt, 1);",
                [
                    ("$installation", Id(installation.Id)),
                    ("$version", policy.Revision),
                    ("$parameters", SqlitePolicyStore.Serialize(policy)),
                    ("$appliedAt", installation.CreatedAt.ToUnixTimeMilliseconds()),
                ],
                cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return 0;
        }).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task MarkRevokedAsync(Guid installationId, CancellationToken cancellationToken)
    {
        await ExecuteAsync(
            "UPDATE installation SET statut = 'revoked' WHERE id = $id AND statut = 'active';",
            [("$id", Id(installationId))],
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task ReplaceCertificateAsync(Guid installationId, KeyReference key, string certificatePem, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(certificatePem);
        var updated = await ExecuteAsync(
            "UPDATE installation SET cle_ref = $key, certificat = $certificate, certificat_expire_le = $expiresAt WHERE id = $id AND statut = 'active';",
            [("$id", Id(installationId)), ("$key", key.Serialize()), ("$certificate", certificatePem), ("$expiresAt", expiresAt.ToUnixTimeMilliseconds())],
            cancellationToken).ConfigureAwait(false);
        if (updated != 1)
        {
            throw new InvalidOperationException("Aucune installation active à mettre à jour.");
        }
    }

    private static string Id(Guid value) => value.ToString("D", CultureInfo.InvariantCulture);

    private static InstallationRecord ReadInstallation(SqliteDataReader reader) =>
        new(
            Guid.Parse(reader.GetString(0)),
            Guid.Parse(reader.GetString(1)),
            Guid.Parse(reader.GetString(2)),
            Guid.Parse(reader.GetString(3)),
            EdgeAddress.Parse(reader.GetString(4)),
            TrustFingerprint.Parse(reader.GetString(8)),
            KeyReference.Deserialize(reader.GetString(5)),
            reader.GetString(9),
            DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(10)),
            reader.GetString(6) == "active" ? InstallationStatus.Active : InstallationStatus.Revoked,
            DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(7)));

    private static async Task<int> RunAsync(SqliteConnection connection, SqliteTransaction? transaction, string sql, (string Name, object Value)[] parameters, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private Task<int> ExecuteAsync(string sql, (string Name, object Value)[] parameters, CancellationToken cancellationToken) =>
        _database.GuardAsync(async () =>
        {
            await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
            return await RunAsync(connection, null, sql, parameters, cancellationToken).ConfigureAwait(false);
        });
}
