using PcSentinel.Server.Common;

namespace PcSentinel.Server.Host;

/// <summary>
/// Emplacements utilisés par le service hôte. Par défaut : dossier d'installation parent du dossier du service
/// (<c>node\node.exe</c>, <c>app\dist\main-api.js</c>) et dossier de données <c>%ProgramData%\PcSentinel\Edge</c>.
/// </summary>
internal sealed class EdgeHostOptions
{
    /// <summary>Dossier d'installation du serveur.</summary>
    public string InstallDirectory { get; set; } = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".."));

    /// <summary>Dossier de données.</summary>
    public string DataDirectory { get; set; } = EdgePaths.Default.DataDirectory;

    /// <summary>Délai laissé au serveur pour s'arrêter proprement.</summary>
    public TimeSpan GracePeriod { get; set; } = TimeSpan.FromSeconds(15);

    /// <summary>Exécutable Node embarqué.</summary>
    public string NodePath => Path.Combine(InstallDirectory, "node", "node.exe");

    /// <summary>Point d'entrée du serveur.</summary>
    public string ScriptPath => Path.Combine(InstallDirectory, "app", "dist", "main-api.js");
}
