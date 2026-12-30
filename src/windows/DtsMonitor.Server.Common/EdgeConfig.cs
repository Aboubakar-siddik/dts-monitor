using System.Text.Json;
using System.Text.Json.Serialization;

namespace DtsMonitor.Server.Common;

/// <summary>Rôle PostgreSQL ; le mot de passe n'est conservé que chiffré (DPAPI machine, G2).</summary>
/// <param name="User">Nom du rôle.</param>
/// <param name="ProtectedPassword">Mot de passe chiffré, en base64.</param>
public sealed record EdgeDatabaseRole(string User, string ProtectedPassword);

/// <summary>Connexion PostgreSQL du serveur.</summary>
/// <param name="Host">Hôte.</param>
/// <param name="Port">Port.</param>
/// <param name="Name">Base.</param>
/// <param name="Schema">Schéma du serveur.</param>
/// <param name="Owner">Rôle propriétaire (migrations).</param>
/// <param name="App">Rôle applicatif.</param>
public sealed record EdgeDatabaseConfig(string Host, int Port, string Name, string Schema, EdgeDatabaseRole Owner, EdgeDatabaseRole App);

/// <summary>Point d'accès des agents.</summary>
/// <param name="Host">Adresse d'écoute.</param>
/// <param name="Port">Port.</param>
public sealed record EdgeAgentEndpoint(string Host, int Port);

/// <summary>Point d'accès d'administration locale.</summary>
/// <param name="Port">Port (boucle locale uniquement).</param>
public sealed record EdgeAdminEndpoint(int Port);

/// <summary>
/// Contenu de <c>edge-config.json</c>, écrit par le gestionnaire et lu par le serveur Node (mêmes noms de propriétés)
/// et par le service hôte, qui seul déchiffre les mots de passe.
/// </summary>
/// <param name="Database">Base de données.</param>
/// <param name="AgentEndpoint">Point d'accès des agents.</param>
/// <param name="AdminEndpoint">Point d'accès d'administration.</param>
/// <param name="RetentionDays">
/// Conservation des mesures brutes en jours (7 à 30, ADR 0013) ; absent : valeur par défaut du serveur (30 jours).
/// </param>
public sealed record EdgeConfig(
    EdgeDatabaseConfig Database,
    EdgeAgentEndpoint AgentEndpoint,
    EdgeAdminEndpoint AdminEndpoint,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? RetentionDays = null)
{
    /// <summary>Conservation minimale des mesures brutes (jours).</summary>
    public const int MinRetentionDays = 7;

    /// <summary>Conservation maximale et par défaut des mesures brutes (jours).</summary>
    public const int MaxRetentionDays = 30;
}

/// <summary>Lecture et écriture atomique de la configuration.</summary>
public static class EdgeConfigStore
{
    /// <summary>Lit la configuration, ou <see langword="null"/> si le serveur n'est pas encore configuré.</summary>
    /// <param name="paths">Emplacements.</param>
    /// <returns>Configuration.</returns>
    /// <exception cref="InvalidDataException">Fichier illisible ou incomplet.</exception>
    public static EdgeConfig? Load(EdgePaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (!File.Exists(paths.ConfigFile))
        {
            return null;
        }

        try
        {
            var config = JsonSerializer.Deserialize(File.ReadAllBytes(paths.ConfigFile), EdgeConfigJsonContext.Default.EdgeConfig);
            if (config is not { Database.Owner: not null, Database.App: not null, AgentEndpoint: not null, AdminEndpoint: not null })
            {
                throw new InvalidDataException("Configuration incomplète.");
            }

            return config.RetentionDays is null or (>= EdgeConfig.MinRetentionDays and <= EdgeConfig.MaxRetentionDays)
                ? config
                : throw new InvalidDataException("Conservation des mesures invalide (7 à 30 jours).");
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException("Fichier de configuration illisible.", exception);
        }
    }

    /// <summary>Écrit la configuration (fichier temporaire puis remplacement).</summary>
    /// <param name="paths">Emplacements.</param>
    /// <param name="config">Configuration.</param>
    public static void Save(EdgePaths paths, EdgeConfig config)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(config);
        Directory.CreateDirectory(paths.DataDirectory);
        var temporary = paths.ConfigFile + ".tmp";
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(config, EdgeConfigJsonContext.Default.EdgeConfig));
        File.Move(temporary, paths.ConfigFile, overwrite: true);
    }
}

/// <summary>Sérialisation JSON de la configuration (noms en camelCase, comme le serveur Node).</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = true)]
[JsonSerializable(typeof(EdgeConfig))]
internal sealed partial class EdgeConfigJsonContext : JsonSerializerContext;
