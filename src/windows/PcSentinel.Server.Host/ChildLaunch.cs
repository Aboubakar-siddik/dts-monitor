using System.Security.Cryptography;
using PcSentinel.Server.Common;

namespace PcSentinel.Server.Host;

/// <summary>Processus à lancer : exécutable, arguments, dossier courant et variables d'environnement ajoutées.</summary>
/// <param name="FileName">Exécutable.</param>
/// <param name="Arguments">Arguments.</param>
/// <param name="WorkingDirectory">Dossier courant.</param>
/// <param name="Environment">Variables ajoutées (jamais journalisées : elles contiennent des secrets).</param>
internal sealed record ChildLaunch(string FileName, IReadOnlyList<string> Arguments, string WorkingDirectory, IReadOnlyDictionary<string, string> Environment);

/// <summary>Le serveur ne peut pas être lancé tant que l'installation ou la configuration n'est pas corrigée.</summary>
/// <param name="message">Explication destinée au journal.</param>
internal sealed class HostConfigurationException(string message) : Exception(message);

/// <summary>
/// Prépare le lancement du serveur Node : configuration lue, mots de passe déchiffrés (DPAPI machine) et transmis
/// uniquement par l'environnement du processus enfant (G2), arrêt propre sur fermeture de l'entrée standard (G3).
/// </summary>
/// <param name="options">Emplacements.</param>
internal sealed class EdgeLaunchFactory(EdgeHostOptions options)
{
    /// <summary>Construit le lancement.</summary>
    /// <returns>Processus à lancer.</returns>
    /// <exception cref="HostConfigurationException">Serveur non installé ou non configuré.</exception>
    public ChildLaunch Create()
    {
        if (!File.Exists(options.NodePath) || !File.Exists(options.ScriptPath))
        {
            throw new HostConfigurationException($"Installation incomplète : {options.NodePath} ou {options.ScriptPath} introuvable. Réparer l'installation.");
        }

        var paths = new EdgePaths(options.DataDirectory);
        EdgeConfig? config;
        try
        {
            config = EdgeConfigStore.Load(paths);
        }
        catch (InvalidDataException exception)
        {
            throw new HostConfigurationException($"{exception.Message} Relancer l'assistant du gestionnaire « PC Sentinel — Serveur ».");
        }

        if (config is null)
        {
            throw new HostConfigurationException("Serveur non configuré : ouvrir le gestionnaire « PC Sentinel — Serveur » et suivre l'assistant.");
        }

        string ownerPassword;
        string appPassword;
        try
        {
            ownerPassword = MachineSecretProtector.Unprotect(config.Database.Owner.ProtectedPassword);
            appPassword = MachineSecretProtector.Unprotect(config.Database.App.ProtectedPassword);
        }
        catch (CryptographicException)
        {
            throw new HostConfigurationException("Mots de passe de la base illisibles sur cette machine : relancer l'assistant du gestionnaire.");
        }

        return new ChildLaunch(
            options.NodePath,
            [options.ScriptPath],
            Path.GetDirectoryName(Path.GetDirectoryName(options.ScriptPath)!)!,
            new Dictionary<string, string>
            {
                ["PC_SENTINEL_EDGE_DATA_DIR"] = options.DataDirectory,
                ["PC_SENTINEL_DB_OWNER_PASSWORD"] = ownerPassword,
                ["PC_SENTINEL_DB_APP_PASSWORD"] = appPassword,
                ["PC_SENTINEL_EDGE_STOP_ON_STDIN_CLOSE"] = "1",
                ["NO_COLOR"] = "1",
                ["NODE_ENV"] = "production",
            });
    }
}
