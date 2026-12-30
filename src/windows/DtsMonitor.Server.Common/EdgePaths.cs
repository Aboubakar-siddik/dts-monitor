namespace DtsMonitor.Server.Common;

/// <summary>
/// Emplacements du dossier de données du serveur local : configuration, jeton d'administration, autorité locale,
/// journaux. Par défaut <c>%ProgramData%\DtsMonitor\Edge</c>, réservé à SYSTEM, aux Administrateurs et au service.
/// </summary>
/// <param name="DataDirectory">Dossier de données.</param>
public sealed record EdgePaths(string DataDirectory)
{
    /// <summary>Dossier de données par défaut.</summary>
    public static EdgePaths Default { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "DtsMonitor", "Edge"));

    /// <summary>Fichier de configuration lu par le serveur et le service hôte.</summary>
    public string ConfigFile => Path.Combine(DataDirectory, "edge-config.json");

    /// <summary>Jeton de l'API d'administration locale.</summary>
    public string AdminTokenFile => Path.Combine(DataDirectory, "admin-token");

    /// <summary>Dossier des journaux.</summary>
    public string LogsDirectory => Path.Combine(DataDirectory, "logs");

    /// <summary>Dossier de l'autorité locale et du certificat serveur.</summary>
    public string PkiDirectory => Path.Combine(DataDirectory, "pki");
}
