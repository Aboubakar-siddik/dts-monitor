using System.IO;
using DtsMonitor.Server.Common;

namespace DtsMonitor.ServerManager.Desktop.Services;

/// <summary>
/// Emplacements utilisés par le gestionnaire : dossier d'installation (parent du dossier du gestionnaire, ou
/// <c>DTS_MONITOR_EDGE_INSTALL_DIR</c> en développement) et dossier de données du serveur.
/// </summary>
/// <param name="InstallDirectory">Dossier d'installation du serveur (<c>node</c>, <c>app</c>).</param>
/// <param name="Paths">Dossier de données.</param>
internal sealed record ManagerEnvironment(string InstallDirectory, EdgePaths Paths)
{
    /// <summary>Environnement de l'application installée.</summary>
    public static ManagerEnvironment Current { get; } = new(
        Environment.GetEnvironmentVariable("DTS_MONITOR_EDGE_INSTALL_DIR") is { Length: > 0 } custom
            ? custom
            : Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..")),
        Environment.GetEnvironmentVariable("DTS_MONITOR_EDGE_DATA_DIR") is { Length: > 0 } data ? new EdgePaths(data) : EdgePaths.Default);

    /// <summary>Node embarqué.</summary>
    public string NodePath => Path.Combine(InstallDirectory, "node", "node.exe");

    /// <summary>Programme de préparation de la base.</summary>
    public string ProvisionScript => Path.Combine(InstallDirectory, "app", "dist", "main-provision.js");
}
