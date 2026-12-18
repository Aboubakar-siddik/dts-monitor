using Microsoft.Data.Sqlite;

namespace PcSentinel.Agent.Infrastructure.Storage;

/// <summary>
/// Base SQLite du poste : création dans un dossier protégé, vérification d'intégrité, migrations internes
/// numérotées (<c>user_version</c>). Journal WAL et écriture synchrone complète : une transaction validée
/// survit à un arrêt brutal. Une connexion est ouverte par opération (aucune connexion partagée).
/// </summary>
public sealed class AgentDatabase
{
    /// <summary>Nom du fichier de base.</summary>
    public const string FileName = "agent.db";

    private const int SqliteCorrupt = 11;
    private const int SqliteNotADatabase = 26;

    private readonly string _connectionString;

    /// <summary>Prépare l'accès à la base.</summary>
    /// <param name="directory">Dossier des données (par défaut <see cref="AgentDataDirectory.DefaultPath"/>).</param>
    public AgentDatabase(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        Directory = directory;
        FilePath = Path.Combine(directory, FileName);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = FilePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
            DefaultTimeout = 30,
        }.ToString();
    }

    /// <summary>Dossier des données.</summary>
    public string Directory { get; }

    /// <summary>Chemin complet du fichier.</summary>
    public string FilePath { get; }

    /// <summary>Version du schéma produite par cette version de l'agent.</summary>
    public static int LatestSchemaVersion => AgentSchema.Migrations.Count;

    /// <summary>
    /// Protège le dossier, vérifie l'intégrité de la base existante puis applique les migrations manquantes.
    /// Un fichier illisible n'est jamais modifié ni supprimé.
    /// </summary>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Version du schéma après migration.</returns>
    /// <exception cref="AgentStoreException">Fichier illisible, base plus récente ou dossier non protégeable.</exception>
    public async Task<int> InitializeAsync(CancellationToken cancellationToken)
    {
        AgentDataDirectory.EnsureProtected(Directory);
        var existed = File.Exists(FilePath);

        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);
        return await GuardAsync(
            async () =>
            {
                if (existed)
                {
                    var check = (string?)await ScalarAsync(connection, "PRAGMA quick_check;", cancellationToken).ConfigureAwait(false);
                    if (!string.Equals(check, "ok", StringComparison.Ordinal))
                    {
                        throw new AgentStoreException(AgentStoreFailure.Unreadable, $"La base locale {FilePath} est endommagée : contrôle d'intégrité en échec.");
                    }
                }

                await ScalarAsync(connection, "PRAGMA journal_mode = WAL;", cancellationToken).ConfigureAwait(false);
                var version = Convert.ToInt32(await ScalarAsync(connection, "PRAGMA user_version;", cancellationToken).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
                if (version > LatestSchemaVersion)
                {
                    throw new AgentStoreException(
                        AgentStoreFailure.NewerSchema,
                        $"La base locale est en version {version}, plus récente que celle de cet agent ({LatestSchemaVersion}). Mettez l'agent à jour.");
                }

                for (var next = version + 1; next <= LatestSchemaVersion; next++)
                {
                    await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                    await using (var command = connection.CreateCommand())
                    {
                        command.Transaction = transaction;
                        command.CommandText = AgentSchema.Migrations[next - 1] + $"\nPRAGMA user_version = {next};";
                        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                    }

                    await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                }

                return LatestSchemaVersion;
            }).ConfigureAwait(false);
    }

    /// <summary>Ouvre une connexion configurée (clés étrangères, écriture synchrone complète, attente sur verrou).</summary>
    /// <param name="cancellationToken">Annulation.</param>
    /// <returns>Connexion ouverte, à libérer par l'appelant.</returns>
    internal async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(_connectionString);
        try
        {
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
            await GuardAsync(async () =>
            {
                await using var command = connection.CreateCommand();
                command.CommandText = "PRAGMA foreign_keys = ON; PRAGMA synchronous = FULL; PRAGMA busy_timeout = 5000;";
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                return 0;
            }).ConfigureAwait(false);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Exécute une opération en traduisant les erreurs d'intégrité SQLite en <see cref="AgentStoreException"/>.</summary>
    /// <typeparam name="T">Type du résultat.</typeparam>
    /// <param name="operation">Opération.</param>
    /// <returns>Résultat de l'opération.</returns>
    internal async Task<T> GuardAsync<T>(Func<Task<T>> operation)
    {
        try
        {
            return await operation().ConfigureAwait(false);
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode is SqliteCorrupt or SqliteNotADatabase)
        {
            throw new AgentStoreException(
                AgentStoreFailure.Unreadable,
                $"La base locale {FilePath} est illisible ou endommagée. Elle a été laissée intacte pour diagnostic.",
                exception);
        }
    }

    private static async Task<object?> ScalarAsync(SqliteConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
    }
}
