using System.IO;
using System.Text;
using DtsMonitor.Server.Common;

namespace DtsMonitor.ServerManager.Desktop.Services;

/// <summary>Lecture du journal du service (fichier du jour, même pendant son écriture).</summary>
internal interface ILogReader
{
    IReadOnlyList<string> ReadTail(int lines);

    string Directory { get; }
}

/// <summary>Lit les dernières lignes du journal le plus récent.</summary>
internal sealed class FileLogReader(EdgePaths paths) : ILogReader
{
    public string Directory => paths.LogsDirectory;

    public IReadOnlyList<string> ReadTail(int lines)
    {
        if (!System.IO.Directory.Exists(paths.LogsDirectory))
        {
            return [];
        }

        var latest = System.IO.Directory.GetFiles(paths.LogsDirectory, "edge-*.log").Order(StringComparer.Ordinal).LastOrDefault();
        if (latest is null)
        {
            return [];
        }

        using var stream = new FileStream(latest, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var queue = new Queue<string>(lines);
        while (reader.ReadLine() is { } line)
        {
            if (queue.Count == lines)
            {
                queue.Dequeue();
            }

            queue.Enqueue(line);
        }

        return [.. queue];
    }
}
