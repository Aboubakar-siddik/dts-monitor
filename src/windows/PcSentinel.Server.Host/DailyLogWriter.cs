using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PcSentinel.Server.Host;

/// <summary>
/// Journal quotidien <c>edge-AAAA-MM-JJ.log</c> (G4) : lignes horodatées, fichier lisible pendant l'écriture par le
/// gestionnaire, fichiers de plus de 14 jours supprimés au changement de jour. Les séquences de couleur sont retirées.
/// </summary>
internal sealed partial class DailyLogWriter : IDisposable
{
    /// <summary>Durée de conservation.</summary>
    public const int RetentionDays = 14;

    private readonly string _directory;
    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private StreamWriter? _writer;
    private DateOnly _day;

    /// <summary>Crée le journal.</summary>
    /// <param name="directory">Dossier des journaux.</param>
    /// <param name="time">Horloge.</param>
    public DailyLogWriter(string directory, TimeProvider time)
    {
        _directory = directory;
        _time = time;
    }

    /// <summary>Nom du fichier d'un jour.</summary>
    /// <param name="day">Jour.</param>
    /// <returns>Nom du fichier.</returns>
    public static string FileNameFor(DateOnly day) => $"edge-{day:yyyy-MM-dd}.log";

    /// <summary>Ajoute une ligne.</summary>
    /// <param name="source">Origine (« hôte » ou « serveur »).</param>
    /// <param name="message">Texte.</param>
    public void Write(string source, string message)
    {
        var now = _time.GetLocalNow();
        var clean = AnsiSequence().Replace(message, string.Empty);
        lock (_lock)
        {
            var writer = WriterFor(DateOnly.FromDateTime(now.DateTime));
            writer.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{now:yyyy-MM-dd HH:mm:ss.fff} [{source}] {clean}"));
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_lock)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }

    private StreamWriter WriterFor(DateOnly day)
    {
        if (_writer is not null && day == _day)
        {
            return _writer;
        }

        _writer?.Dispose();
        Directory.CreateDirectory(_directory);
        var stream = new FileStream(Path.Combine(_directory, FileNameFor(day)), FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        _writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)) { AutoFlush = true };
        _day = day;
        Purge(day);
        return _writer;
    }

    private void Purge(DateOnly today)
    {
        foreach (var file in Directory.EnumerateFiles(_directory, "edge-*.log"))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            if (DateOnly.TryParseExact(name["edge-".Length..], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                && day < today.AddDays(-RetentionDays))
            {
                try
                {
                    File.Delete(file);
                }
                catch (IOException)
                {
                    // Fichier ouvert par un lecteur : supprimé au prochain changement de jour.
                }
            }
        }
    }

    [GeneratedRegex("\\x1B\\[[0-9;]*[A-Za-z]")]
    private static partial Regex AnsiSequence();
}
