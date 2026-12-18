namespace PcSentinel.Architecture.Tests;

internal static class RepositoryPaths
{
    /// <summary>Remonte depuis le dossier d'exécution jusqu'à la racine du dépôt (fichier global.json).</summary>
    public static DirectoryInfo FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "global.json")))
        {
            directory = directory.Parent;
        }

        return directory ?? throw new DirectoryNotFoundException("Racine du dépôt introuvable (global.json).");
    }
}
