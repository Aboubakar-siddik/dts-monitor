using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using DtsMonitor.Windows.LocalChannel;

namespace DtsMonitor.Agent.Desktop.ViewModels;

/// <summary>Carte de l'écran Performances.</summary>
internal sealed record PerformanceCard(string Title, string Value, string Detail, Severity Severity);

/// <summary>
/// Écran Performances (P3, tâche 4.11 partie 2) : dernières mesures du poste et courbes des 60 dernières minutes
/// pour le processeur et la mémoire. Une mesure absente affiche sa raison réelle, jamais une valeur inventée.
/// </summary>
internal sealed partial class PerformanceViewModel : ObservableObject
{
    /// <summary>Taille logique du tracé des courbes (étiré à l'affichage).</summary>
    public const double ChartWidth = 600;

    /// <summary>Hauteur logique du tracé.</summary>
    public const double ChartHeight = 120;

    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    [ObservableProperty]
    public partial string Headline { get; set; } = "Lecture des mesures…";

    [ObservableProperty]
    public partial string HeadlineDetail { get; set; } = string.Empty;

    [ObservableProperty]
    public partial PointCollection CpuPoints { get; set; } = [];

    [ObservableProperty]
    public partial PointCollection MemoryPoints { get; set; } = [];

    [ObservableProperty]
    public partial string CpuSummary { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string MemorySummary { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasHistory { get; set; }

    public ObservableCollection<PerformanceCard> Cards { get; } = [];

    public void ShowUnavailable(string reason)
    {
        Headline = "Mesures indisponibles";
        HeadlineDetail = reason;
        Cards.Clear();
        HasHistory = false;
    }

    public void Update(MeasurementsView view, bool isEnrolled, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(view);
        Cards.Clear();
        if (view.Series.Count == 0)
        {
            Headline = "Aucune mesure pour l'instant";
            HeadlineDetail = isEnrolled
                ? "Les premières mesures arrivent dans la minute qui suit le démarrage du service."
                : "La collecte commence une fois le poste enrôlé auprès d'un serveur local.";
            HasHistory = false;
            return;
        }

        Headline = "Mesures du poste";
        HeadlineDetail = view.CollectingSince is { } since
            ? $"Valeurs relevées par le service depuis {Labels.Ago(since, now)} ; historique des 60 dernières minutes, conservé tant que le service fonctionne."
            : string.Empty;

        var bySeries = view.Series.ToLookup(series => series.Metric);
        AddCpu(bySeries["cpu.usage"]);
        AddMemory(bySeries["memory.used"].FirstOrDefault(), bySeries["memory.available"].FirstOrDefault());
        foreach (var gpu in bySeries["gpu.usage"])
        {
            Cards.Add(new PerformanceCard($"Carte graphique ({gpu.Component})", Labels.Measurement(gpu), Since(gpu, now), gpu.Value is >= 90 ? Severity.Warning : SeverityOf(gpu)));
        }

        foreach (var temperature in bySeries["temperature"])
        {
            Cards.Add(new PerformanceCard($"Température ({temperature.Component})", Labels.Measurement(temperature), Since(temperature, now), temperature.Value is >= 85 ? Severity.Warning : SeverityOf(temperature)));
        }

        foreach (var volume in bySeries["volume.free"])
        {
            Cards.Add(new PerformanceCard($"Espace libre ({volume.Component})", Labels.Measurement(volume), Since(volume, now), SeverityOf(volume)));
        }

        var received = bySeries["network.rx"].ToDictionary(series => series.Component, StringComparer.Ordinal);
        foreach (var sent in bySeries["network.tx"])
        {
            received.TryGetValue(sent.Component, out var rx);
            var value = rx is null ? $"envoyé {Labels.Measurement(sent)}" : $"reçu {Labels.Measurement(rx)} · envoyé {Labels.Measurement(sent)}";
            Cards.Add(new PerformanceCard($"Réseau ({sent.Component})", value, Since(sent, now), SeverityOf(sent)));
        }

        var cpu = bySeries["cpu.usage"].FirstOrDefault();
        var cpuHistory = cpu?.History.Select(point => (point.Minute, point.Value)).ToArray() ?? [];
        var memoryHistory = MemoryPercentHistory(bySeries["memory.used"].FirstOrDefault(), bySeries["memory.available"].FirstOrDefault());
        CpuPoints = Points(cpuHistory, now);
        MemoryPoints = Points(memoryHistory, now);
        CpuSummary = Summary("Processeur", cpuHistory);
        MemorySummary = Summary("Mémoire utilisée", memoryHistory);
        HasHistory = cpuHistory.Length > 1 || memoryHistory.Length > 1;
    }

    private void AddCpu(IEnumerable<MeasurementSeriesView> series)
    {
        foreach (var cpu in series)
        {
            Cards.Add(new PerformanceCard("Processeur", Labels.Measurement(cpu), "Utilisation moyenne de tous les cœurs", cpu.Value is >= 90 ? Severity.Warning : SeverityOf(cpu)));
        }
    }

    private void AddMemory(MeasurementSeriesView? used, MeasurementSeriesView? available)
    {
        if (used is null && available is null)
        {
            return;
        }

        if (used?.Value is { } usedBytes && available?.Value is { } availableBytes && usedBytes + availableBytes > 0)
        {
            var percent = usedBytes / (usedBytes + availableBytes) * 100;
            Cards.Add(new PerformanceCard(
                "Mémoire",
                $"{Labels.Bytes(usedBytes)} utilisés sur {Labels.Bytes(usedBytes + availableBytes)}",
                $"{percent.ToString("0", French)} % utilisés · {Labels.Bytes(availableBytes)} disponibles",
                percent >= 90 ? Severity.Warning : Severity.Good));
            return;
        }

        var reference = used ?? available!;
        Cards.Add(new PerformanceCard("Mémoire", Labels.Measurement(reference), string.Empty, SeverityOf(reference)));
    }

    private static (DateTimeOffset Minute, double Value)[] MemoryPercentHistory(MeasurementSeriesView? used, MeasurementSeriesView? available)
    {
        if (used is null || available is null)
        {
            return [];
        }

        var free = available.History.ToDictionary(point => point.Minute, point => point.Value);
        return used.History
            .Where(point => free.ContainsKey(point.Minute) && point.Value + free[point.Minute] > 0)
            .Select(point => (point.Minute, point.Value / (point.Value + free[point.Minute]) * 100))
            .ToArray();
    }

    /// <summary>Tracé de 0 à 100 % sur les 60 dernières minutes (abscisse : temps, ordonnée : pourcentage).</summary>
    internal static PointCollection Points(IReadOnlyList<(DateTimeOffset Minute, double Value)> history, DateTimeOffset now)
    {
        var start = now - TimeSpan.FromMinutes(60);
        var points = new PointCollection();
        foreach (var (minute, value) in history.OrderBy(point => point.Minute))
        {
            var x = Math.Clamp((minute - start).TotalMinutes / 60, 0, 1) * ChartWidth;
            var y = ChartHeight - (Math.Clamp(value, 0, 100) / 100 * ChartHeight);
            points.Add(new Point(Math.Round(x, 1), Math.Round(y, 1)));
        }

        points.Freeze();
        return points;
    }

    private static string Summary(string label, (DateTimeOffset Minute, double Value)[] history) =>
        history.Length == 0
            ? $"{label} : historique en cours de constitution."
            : string.Create(French, $"{label} : moyenne {history.Average(point => point.Value):0} %, maximum {history.Max(point => point.Value):0} % sur {history.Length} min");

    private static string Since(MeasurementSeriesView series, DateTimeOffset now) => $"Relevé {Labels.Ago(series.MeasuredAt, now)}";

    private static Severity SeverityOf(MeasurementSeriesView series) => series.Quality switch
    {
        "valid" => Severity.Good,
        "warming" or "unsupported" or "disabled" => Severity.Neutral,
        _ => Severity.Warning,
    };
}
