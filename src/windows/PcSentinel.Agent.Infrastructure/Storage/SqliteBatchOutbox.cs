using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using PcSentinel.Agent.Application.Outbox;
using PcSentinel.Agent.Domain.Batches;
using PcSentinel.Agent.Domain.Delivery;
using PcSentinel.Agent.Infrastructure.Transport;
using PcSentinel.Contracts.Agent;

namespace PcSentinel.Agent.Infrastructure.Storage;

/// <summary>Quota de la boîte d'envoi.</summary>
/// <param name="MaxBatches">Nombre maximal de lots conservés (en attente ou isolés).</param>
/// <param name="MaxContentBytes">Taille maximale cumulée des contenus chiffrés.</param>
/// <param name="WarningRatio">Taux de remplissage déclenchant l'alerte.</param>
public sealed record OutboxQuota(int MaxBatches, long MaxContentBytes, double WarningRatio)
{
    /// <summary>Quota retenu (ADR 0008) : 5 000 lots, 64 Mio, alerte à 80 %.</summary>
    public static OutboxQuota Default { get; } = new(5_000, 64L * 1024 * 1024, 0.8);
}

/// <summary>Niveau de remplissage de la boîte d'envoi.</summary>
public enum OutboxLevel
{
    /// <summary>Sous le seuil d'alerte.</summary>
    Normal,

    /// <summary>Seuil d'alerte atteint : la saturation approche.</summary>
    Warning,

    /// <summary>Quota atteint : les nouveaux lots sont refusés.</summary>
    Full,
}

/// <summary>Occupation de la boîte d'envoi.</summary>
/// <param name="BatchCount">Lots conservés.</param>
/// <param name="ContentBytes">Taille cumulée des contenus.</param>
/// <param name="PendingCount">Lots en attente d'envoi.</param>
/// <param name="IsolatedCount">Lots refusés, en conflit ou illisibles, conservés pour diagnostic.</param>
/// <param name="Quota">Quota appliqué.</param>
public sealed record OutboxUsage(int BatchCount, long ContentBytes, int PendingCount, int IsolatedCount, OutboxQuota Quota)
{
    /// <summary>Taux de remplissage le plus élevé entre nombre de lots et taille.</summary>
    public double FillRatio => Math.Max(BatchCount / (double)Quota.MaxBatches, ContentBytes / (double)Quota.MaxContentBytes);

    /// <summary>Niveau de remplissage.</summary>
    public OutboxLevel Level => FillRatio >= 1 ? OutboxLevel.Full : FillRatio >= Quota.WarningRatio ? OutboxLevel.Warning : OutboxLevel.Normal;
}

/// <summary>Lot prêt à être envoyé : suivi de livraison et contenu au format du contrat, identiques à chaque renvoi.</summary>
/// <param name="Delivery">Suivi de livraison.</param>
/// <param name="Content">Contenu du lot.</param>
public sealed record OutboxEntry(BatchDelivery Delivery, LocalBatchDto Content);

/// <summary>Lots à envoyer et lots écartés car illisibles.</summary>
/// <param name="Entries">Lots prêts, par séquence croissante.</param>
/// <param name="UnreadableCount">Lots isolés lors de cette lecture (contenu altéré ou indéchiffrable).</param>
public sealed record OutboxReadResult(IReadOnlyList<OutboxEntry> Entries, int UnreadableCount);

/// <summary>État de transmission présenté par l'interface locale (table <c>livraison</c>).</summary>
/// <param name="ConfirmedAt">Dernière confirmation reçue.</param>
/// <param name="ContinuousSequence">Plus grande séquence en deçà de laquelle tout est confirmé, sans lacune.</param>
/// <param name="AssignedSequence">Dernière séquence attribuée (D1).</param>
/// <param name="MissingSince">Date du plus ancien lot non confirmé.</param>
/// <param name="State">clear, pending ou blocked.</param>
public sealed record DeliveryProgress(DateTimeOffset? ConfirmedAt, long ContinuousSequence, long AssignedSequence, DateTimeOffset? MissingSince, string State);

/// <summary>
/// Boîte d'envoi durable en SQLite. Chaque lot est écrit, chiffré, avant toute tentative d'envoi ; il n'est retiré
/// qu'après confirmation du serveur. Identifiant, séquence et contenu ne changent jamais lors des renvois.
/// </summary>
public sealed class SqliteBatchOutbox : IBatchOutbox
{
    private readonly AgentDatabase _database;
    private readonly string _installationId;
    private readonly IContentProtector _protector;
    private readonly TimeProvider _timeProvider;

    /// <summary>Crée la boîte d'envoi d'une installation.</summary>
    /// <param name="database">Base initialisée.</param>
    /// <param name="installationId">Installation active.</param>
    /// <param name="protector">Chiffrement des contenus.</param>
    /// <param name="timeProvider">Horloge.</param>
    /// <param name="quota">Quota, par défaut <see cref="OutboxQuota.Default"/>.</param>
    public SqliteBatchOutbox(AgentDatabase database, Guid installationId, IContentProtector protector, TimeProvider timeProvider, OutboxQuota? quota = null)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(protector);
        ArgumentNullException.ThrowIfNull(timeProvider);
        if (installationId == Guid.Empty)
        {
            throw new ArgumentException("L'installation doit être identifiée.", nameof(installationId));
        }

        _database = database;
        _installationId = installationId.ToString("D", CultureInfo.InvariantCulture);
        _protector = protector;
        _timeProvider = timeProvider;
        Quota = quota ?? OutboxQuota.Default;
    }

    /// <summary>Quota appliqué.</summary>
    public OutboxQuota Quota { get; }

    /// <inheritdoc />
    /// <exception cref="OutboxFullException">Le quota serait dépassé ; rien n'est écrit.</exception>
    public async Task<IReadOnlyList<LocalBatch>> EnqueueAsync(IReadOnlyList<BatchDraft> drafts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(drafts);
        if (drafts.Count == 0)
        {
            return [];
        }

        return await _database.GuardAsync(async () =>
        {
            await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

            await EnsureActiveInstallationAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
            var usage = await ReadUsageAsync(connection, transaction, cancellationToken).ConfigureAwait(false);
            var assigned = (long)(await ScalarAsync(connection, transaction, "SELECT seq_attribuee FROM livraison WHERE installation_id = $installation;", cancellationToken).ConfigureAwait(false) ?? 0L);

            var createdAt = _timeProvider.GetUtcNow().ToUniversalTime();
            var rows = new List<(LocalBatch Batch, byte[] Content, byte[] Fingerprint)>(drafts.Count);
            foreach (var draft in drafts)
            {
                var batch = draft.ToBatch(BatchId.New(), ++assigned, createdAt);
                var json = JsonSerializer.SerializeToUtf8Bytes(AgentContractMapper.ToDto(batch), AgentJsonContext.Default.LocalBatchDto);
                rows.Add((batch, _protector.Protect(json), SHA256.HashData(json)));
            }

            var addedBytes = rows.Sum(row => (long)row.Content.Length);
            if (usage.BatchCount + rows.Count > Quota.MaxBatches || usage.ContentBytes + addedBytes > Quota.MaxContentBytes)
            {
                throw new OutboxFullException(
                    $"Boîte d'envoi pleine ({usage.BatchCount} lot(s), {usage.ContentBytes} octet(s)) : {rows.Count} nouveau(x) lot(s) refusé(s), aucun lot existant supprimé.");
            }

            foreach (var (batch, content, fingerprint) in rows)
            {
                await using var insert = Command(connection, transaction, """
                    INSERT INTO lot (id, installation_id, sequence, mesure_le, contenu, empreinte, etat, reprise_le, essais)
                    VALUES ($id, $installation, $sequence, $createdAt, $content, $fingerprint, 'pending', $createdAt, 0);
                    """);
                insert.Parameters.AddWithValue("$id", batch.Id.ToString());
                insert.Parameters.AddWithValue("$sequence", batch.Sequence);
                insert.Parameters.AddWithValue("$createdAt", createdAt.ToUnixTimeMilliseconds());
                insert.Parameters.AddWithValue("$content", content);
                insert.Parameters.AddWithValue("$fingerprint", fingerprint);
                await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var update = Command(connection, transaction, "UPDATE livraison SET seq_attribuee = $assigned WHERE installation_id = $installation;"))
            {
                update.Parameters.AddWithValue("$assigned", assigned);
                await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await RefreshProgressAsync(connection, transaction, confirmedAt: null, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return (IReadOnlyList<LocalBatch>)rows.Select(row => row.Batch).ToArray();
        }).ConfigureAwait(false);
    }

    /// <summary>Lit l'occupation de la boîte d'envoi.</summary>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Occupation et niveau d'alerte.</returns>
    public async Task<OutboxUsage> GetUsageAsync(CancellationToken cancellationToken)
    {
        return await _database.GuardAsync(async () =>
        {
            await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
            return await ReadUsageAsync(connection, null, cancellationToken).ConfigureAwait(false);
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Lit les lots en attente dont l'échéance de renvoi est atteinte, par séquence croissante. Un lot dont le contenu
    /// est indéchiffrable ou ne correspond plus à son empreinte est isolé (<c>unreadable</c>) et jamais envoyé.
    /// </summary>
    /// <param name="maxBatches">Nombre maximal de lots (50 pour un envoi).</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Lots prêts et nombre de lots isolés.</returns>
    public async Task<OutboxReadResult> ReadDueAsync(int maxBatches, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxBatches, 1);
        var now = _timeProvider.GetUtcNow().ToUniversalTime();

        return await _database.GuardAsync(async () =>
        {
            await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
            var entries = new List<OutboxEntry>();
            var unreadable = new List<string>();

            await using (var select = Command(connection, null, """
                SELECT id, sequence, mesure_le, contenu, empreinte, essais, reprise_le
                FROM lot
                WHERE installation_id = $installation AND etat = 'pending' AND (reprise_le IS NULL OR reprise_le <= $now)
                ORDER BY sequence
                LIMIT $max;
                """))
            {
                select.Parameters.AddWithValue("$now", now.ToUnixTimeMilliseconds());
                select.Parameters.AddWithValue("$max", maxBatches);
                await using var reader = await select.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    var id = reader.GetString(0);
                    var sequence = reader.GetInt64(1);
                    var content = TryOpen(id, sequence, (byte[])reader[3], (byte[])reader[4]);
                    if (content is null)
                    {
                        unreadable.Add(id);
                        continue;
                    }

                    var queuedAt = DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(2));
                    var nextAttempt = reader.IsDBNull(6) ? queuedAt : DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(6));
                    var delivery = BatchDelivery.Restore(new BatchId(Guid.Parse(id)), sequence, queuedAt, DeliveryState.Pending, reader.GetInt32(5), nextAttempt, lastCode: null);
                    entries.Add(new OutboxEntry(delivery, content));
                }
            }

            if (unreadable.Count > 0)
            {
                await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                foreach (var id in unreadable)
                {
                    await using var isolate = Command(connection, transaction, "UPDATE lot SET etat = 'unreadable' WHERE id = $id AND installation_id = $installation;");
                    isolate.Parameters.AddWithValue("$id", id);
                    await isolate.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }

                await RefreshProgressAsync(connection, transaction, confirmedAt: null, cancellationToken).ConfigureAwait(false);
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            }

            return new OutboxReadResult(entries, unreadable.Count);
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Enregistre les résultats de livraison : lot confirmé retiré, lot refusé ou en conflit isolé,
    /// lot à renvoyer conservé avec son nombre d'essais et sa nouvelle échéance.
    /// </summary>
    /// <param name="deliveries">Suivis mis à jour par <see cref="BatchDelivery.RecordOutcome"/>.</param>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Tâche d'écriture.</returns>
    /// <exception cref="InvalidOperationException">Un suivi ne correspond à aucun lot en attente.</exception>
    public async Task SaveOutcomesAsync(IReadOnlyCollection<BatchDelivery> deliveries, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(deliveries);
        if (deliveries.Count == 0)
        {
            return;
        }

        var now = _timeProvider.GetUtcNow().ToUniversalTime();
        await _database.GuardAsync(async () =>
        {
            await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            var anyConfirmed = false;

            foreach (var delivery in deliveries)
            {
                SqliteCommand command;
                switch (delivery.State)
                {
                    case DeliveryState.Confirmed:
                        anyConfirmed = true;
                        command = Command(connection, transaction, "DELETE FROM lot WHERE id = $id AND installation_id = $installation AND etat = 'pending';");
                        break;
                    case DeliveryState.Quarantined:
                        command = Command(connection, transaction, "UPDATE lot SET etat = 'quarantined', essais = $attempts WHERE id = $id AND installation_id = $installation AND etat = 'pending';");
                        command.Parameters.AddWithValue("$attempts", delivery.Attempts);
                        break;
                    default:
                        command = Command(connection, transaction, "UPDATE lot SET essais = $attempts, reprise_le = $next WHERE id = $id AND installation_id = $installation AND etat = 'pending';");
                        command.Parameters.AddWithValue("$attempts", delivery.Attempts);
                        command.Parameters.AddWithValue("$next", delivery.NextAttemptAt.ToUnixTimeMilliseconds());
                        break;
                }

                await using (command)
                {
                    command.Parameters.AddWithValue("$id", delivery.BatchId.ToString());
                    if (await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false) != 1)
                    {
                        throw new InvalidOperationException($"Le lot {delivery.BatchId} n'est pas en attente dans la boîte d'envoi.");
                    }
                }
            }

            await RefreshProgressAsync(connection, transaction, anyConfirmed ? now : null, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return 0;
        }).ConfigureAwait(false);
    }

    /// <summary>Lit l'état de transmission.</summary>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>État, ou <see langword="null"/> si aucun lot n'a encore été écrit.</returns>
    public async Task<DeliveryProgress?> GetProgressAsync(CancellationToken cancellationToken)
    {
        return await _database.GuardAsync(async () =>
        {
            await using var connection = await _database.OpenAsync(cancellationToken).ConfigureAwait(false);
            await using var select = Command(connection, null, "SELECT confirme_le, seq_continue, seq_attribuee, manque_depuis, etat FROM livraison WHERE installation_id = $installation;");
            await using var reader = await select.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            if (!await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            return new DeliveryProgress(
                reader.IsDBNull(0) ? null : DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(0)),
                reader.GetInt64(1),
                reader.GetInt64(2),
                reader.IsDBNull(3) ? null : DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(3)),
                reader.GetString(4));
        }).ConfigureAwait(false);
    }

    private LocalBatchDto? TryOpen(string id, long sequence, byte[] protectedContent, byte[] fingerprint)
    {
        try
        {
            var json = _protector.Unprotect(protectedContent);
            if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(json), fingerprint))
            {
                return null;
            }

            var content = JsonSerializer.Deserialize(json, AgentJsonContext.Default.LocalBatchDto);
            return content is not null
                && string.Equals(content.Id.ToString("D"), id, StringComparison.OrdinalIgnoreCase)
                && content.Sequence == sequence
                ? content
                : null;
        }
        catch (Exception exception) when (exception is CryptographicException or JsonException)
        {
            return null;
        }
    }

    private async Task EnsureActiveInstallationAsync(SqliteConnection connection, SqliteTransaction transaction, CancellationToken cancellationToken)
    {
        var active = await ScalarAsync(connection, transaction, "SELECT 1 FROM installation WHERE id = $installation AND statut = 'active';", cancellationToken).ConfigureAwait(false);
        if (active is null)
        {
            throw new InvalidOperationException("Aucune installation active ne correspond à cette boîte d'envoi : l'agent doit être enrôlé.");
        }

        await using var insert = Command(connection, transaction, "INSERT OR IGNORE INTO livraison (installation_id, seq_continue, seq_attribuee, etat) VALUES ($installation, 0, 0, 'clear');");
        await insert.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<OutboxUsage> ReadUsageAsync(SqliteConnection connection, SqliteTransaction? transaction, CancellationToken cancellationToken)
    {
        await using var select = Command(connection, transaction, """
            SELECT count(*), coalesce(sum(length(contenu)), 0), coalesce(sum(etat = 'pending'), 0)
            FROM lot WHERE installation_id = $installation;
            """);
        await using var reader = await select.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        var count = reader.GetInt32(0);
        var pending = reader.GetInt32(2);
        return new OutboxUsage(count, reader.GetInt64(1), pending, count - pending, Quota);
    }

    private async Task RefreshProgressAsync(SqliteConnection connection, SqliteTransaction transaction, DateTimeOffset? confirmedAt, CancellationToken cancellationToken)
    {
        await using var update = Command(connection, transaction, """
            UPDATE livraison SET
                seq_continue = coalesce((SELECT min(sequence) FROM lot WHERE installation_id = $installation) - 1, seq_attribuee),
                manque_depuis = (SELECT min(mesure_le) FROM lot WHERE installation_id = $installation),
                etat = CASE
                    WHEN EXISTS (SELECT 1 FROM lot WHERE installation_id = $installation AND etat <> 'pending') THEN 'blocked'
                    WHEN EXISTS (SELECT 1 FROM lot WHERE installation_id = $installation) THEN 'pending'
                    ELSE 'clear' END,
                confirme_le = coalesce($confirmedAt, confirme_le)
            WHERE installation_id = $installation;
            """);
        update.Parameters.AddWithValue("$confirmedAt", (object?)confirmedAt?.ToUnixTimeMilliseconds() ?? DBNull.Value);
        await update.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private SqliteCommand Command(SqliteConnection connection, SqliteTransaction? transaction, string sql)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        command.Parameters.AddWithValue("$installation", _installationId);
        return command;
    }

    private async Task<object?> ScalarAsync(SqliteConnection connection, SqliteTransaction transaction, string sql, CancellationToken cancellationToken)
    {
        await using var command = Command(connection, transaction, sql);
        var value = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        return value is DBNull ? null : value;
    }
}
