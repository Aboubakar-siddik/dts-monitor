using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using DtsMonitor.ServerManager.Desktop.Services;

namespace DtsMonitor.ServerManager.Desktop.ViewModels;

/// <summary>Période proposée.</summary>
internal sealed record HistoryPeriod(string Label, TimeSpan Span);

/// <summary>Indicateur proposé.</summary>
internal sealed record HistoryMetric(string Metric, string Label);

/// <summary>Morceau continu d'une courbe (une lacune interrompt le tracé).</summary>
internal sealed record ChartSegment(PointCollection Points, Brush Stroke, double Thickness = 2);

/// <summary>Légende d'une courbe.</summary>
internal sealed record ChartLegend(string Text, Brush Stroke);

/// <summary>Courbe calculée d'un composant, en coordonnées du graphique.</summary>
internal sealed record CurveData(string Component, IReadOnlyList<IReadOnlyList<Point>> Segments, double Average, double Maximum);

/// <summary>Graphique calculé : courbes et échelle verticale.</summary>
internal sealed record ChartData(IReadOnlyList<CurveData> Curves, double ScaleMaximum, string Unit, int Seconds);

/// <summary>
/// Carte « Historique » de la fiche d'un poste (lot 5.3, provisoire avant le tableau de bord Web) : un indicateur sur
/// 1 h, 24 h, 7 jours ou 30 jours, une courbe par composant. Le serveur choisit le niveau (mesures brutes jusqu'à
/// 24 h, moyennes horaires jusqu'à 8 jours, journalières au-delà) ; une période sans mesure valide interrompt la
/// courbe au lieu d'être tracée comme un zéro.
/// </summary>
internal sealed partial class HistoryViewModel : ObservableObject
{
    public const double ChartWidth = 600;
    public const double ChartHeight = 140;

    private static readonly IReadOnlyList<HistoryPeriod> AllPeriods =
    [
        new("1 heure", TimeSpan.FromHours(1)),
        new("24 heures", TimeSpan.FromHours(24)),
        new("7 jours", TimeSpan.FromDays(7)),
        new("30 jours", TimeSpan.FromDays(30)),
    ];

    private static readonly IReadOnlyList<HistoryMetric> AllMetrics =
    [
        new("cpu.usage", "Processeur"),
        new("memory.used", "Mémoire utilisée"),
        new("volume.free", "Espace libre"),
        new("network.rx", "Réseau reçu"),
        new("network.tx", "Réseau envoyé"),
    ];

    private static readonly Brush[] Palette = CreatePalette("#0969DA", "#8250DF", "#1A7F37", "#BF8700", "#CF222E", "#57606A");

    private readonly IEdgeAdminClient _admin;
    private readonly string _assetId;
    private readonly TimeProvider _time;
    private int _generation;
    private bool _loading;
    private DateTimeOffset? _loadedAt;

    /// <summary>Délai minimal entre deux relectures automatiques des courbes.</summary>
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(1);

    public HistoryViewModel(IEdgeAdminClient admin, string assetId, TimeProvider time)
    {
        _admin = admin;
        _assetId = assetId;
        _time = time;
    }

    public IReadOnlyList<HistoryPeriod> Periods { get; } = AllPeriods;

    public IReadOnlyList<HistoryMetric> Metrics { get; } = AllMetrics;

    [ObservableProperty]
    public partial HistoryPeriod SelectedPeriod { get; set; } = AllPeriods[1];

    [ObservableProperty]
    public partial HistoryMetric SelectedMetric { get; set; } = AllMetrics[0];

    [ObservableProperty]
    public partial IReadOnlyList<ChartSegment> Segments { get; set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<ChartLegend> Legend { get; set; } = [];

    [ObservableProperty]
    public partial bool HasData { get; set; }

    [ObservableProperty]
    public partial string Message { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string MaximumLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StartLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EndLabel { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string LevelLabel { get; set; } = string.Empty;

    partial void OnSelectedPeriodChanged(HistoryPeriod value) => _ = LoadAsync();

    partial void OnSelectedMetricChanged(HistoryMetric value) => _ = LoadAsync();

    /// <summary>Lit la période choisie jusqu'à maintenant ; une réponse dépassée par un autre choix est ignorée.</summary>
    public async Task LoadAsync()
    {
        var generation = ++_generation;
        var metric = SelectedMetric;
        var end = _time.GetUtcNow();
        var start = end - SelectedPeriod.Span;
        _loadedAt = end;
        if (!HasData)
        {
            Message = "Chargement…";
        }

        IReadOnlyList<SeriesPoint> points;
        _loading = true;
        try
        {
            points = await _admin.GetSeriesAsync(_assetId, metric.Metric, start, end, CancellationToken.None);
        }
        catch (EdgeAdminException failure)
        {
            if (generation == _generation)
            {
                Show(null, start, end, metric);
                Message = failure.Message;
            }

            return;
        }
        finally
        {
            if (generation == _generation)
            {
                _loading = false;
            }
        }

        if (generation == _generation)
        {
            Show(points.Count == 0 ? null : Build(points, start, end), start, end, metric);
        }
    }

    /// <summary>Relit la période choisie si la dernière lecture date d'au moins une minute (actualisation périodique).</summary>
    public Task RefreshIfDueAsync() =>
        _loading || (_loadedAt is { } at && _time.GetUtcNow() - at < RefreshInterval) ? Task.CompletedTask : LoadAsync();

    /// <summary>
    /// Convertit les points en courbes : abscisse proportionnelle au temps (milieu de l'intervalle pour les moyennes),
    /// ordonnée de 0 au maximum de l'échelle (100 pour un pourcentage). Une coupure intervient sur un point sans
    /// moyenne ou un écart de plus d'une fois et demie la durée d'un point.
    /// </summary>
    internal static ChartData Build(IReadOnlyList<SeriesPoint> points, DateTimeOffset start, DateTimeOffset end)
    {
        ArgumentNullException.ThrowIfNull(points);
        var unit = points[0].Unit;
        var seconds = points[0].Seconds;
        var valid = points.Where(point => point.Average is not null).ToList();
        var peak = valid.Count == 0 ? 0 : valid.Max(point => point.Average!.Value);
        var scale = unit == "percent" ? 100 : NiceCeiling(peak);
        var span = (end - start).TotalSeconds;

        var curves = new List<CurveData>();
        foreach (var group in points.GroupBy(point => point.Component, StringComparer.Ordinal))
        {
            var segments = new List<IReadOnlyList<Point>>();
            var current = new List<Point>();
            SeriesPoint? previous = null;
            foreach (var point in group.OrderBy(item => item.Start))
            {
                var gap = previous is not null && (point.Start - previous.Start).TotalSeconds > 1.5 * point.Seconds;
                if ((point.Average is null || gap) && current.Count > 0)
                {
                    segments.Add(Finish(current));
                    current = [];
                }

                if (point.Average is { } average)
                {
                    var middle = point.Seconds >= 3600 ? point.Start.AddSeconds(point.Seconds / 2.0) : point.Start;
                    var x = Math.Clamp((middle - start).TotalSeconds / span, 0, 1) * ChartWidth;
                    var y = ChartHeight - (Math.Clamp(average / scale, 0, 1) * ChartHeight);
                    current.Add(new Point(Math.Round(x, 1), Math.Round(y, 1)));
                }

                previous = point;
            }

            if (current.Count > 0)
            {
                segments.Add(Finish(current));
            }

            var weighted = group.Where(point => point.Average is not null).ToList();
            var validCount = weighted.Sum(point => point.ValidCount);
            curves.Add(new CurveData(
                group.Key,
                segments,
                validCount == 0 ? double.NaN : weighted.Sum(point => point.Average!.Value * point.ValidCount) / validCount,
                weighted.Count == 0 ? double.NaN : weighted.Max(point => point.Average!.Value)));
        }

        return new ChartData(curves, scale, unit, seconds);
    }

    /// <summary>Un point isolé devient un segment très court, dessiné comme un rond (extrémités arrondies, trait épais).</summary>
    private static List<Point> Finish(List<Point> points) =>
        points.Count == 1 ? [new Point(Math.Max(0, points[0].X - 0.5), points[0].Y), new Point(Math.Min(ChartWidth, points[0].X + 0.5), points[0].Y)] : points;

    /// <summary>Indique un segment issu d'un point isolé.</summary>
    internal static bool IsDot(IReadOnlyList<Point> segment) =>
        segment.Count == 2 && Math.Abs(segment[1].X - segment[0].X) <= 1 && segment[1].Y.Equals(segment[0].Y);

    /// <summary>Plafond lisible de l'échelle (1, 2 ou 5 × 10ⁿ au-dessus du maximum).</summary>
    internal static double NiceCeiling(double value)
    {
        if (value <= 0 || double.IsNaN(value))
        {
            return 1;
        }

        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(value)));
        foreach (var step in new[] { 1.0, 2.0, 5.0, 10.0 })
        {
            if (step * magnitude >= value)
            {
                return step * magnitude;
            }
        }

        return 10 * magnitude;
    }

    private void Show(ChartData? chart, DateTimeOffset start, DateTimeOffset end, HistoryMetric metric)
    {
        var span = end - start;
        var format = span <= TimeSpan.FromHours(1) ? "HH:mm" : span <= TimeSpan.FromDays(8) ? "dd/MM HH:mm" : "dd/MM";
        StartLabel = start.ToLocalTime().ToString(format, Formats.French);
        EndLabel = end.ToLocalTime().ToString(format, Formats.French);
        if (chart is null)
        {
            Segments = [];
            Legend = [];
            HasData = false;
            MaximumLabel = string.Empty;
            LevelLabel = string.Empty;
            Message = $"Aucune mesure « {metric.Label} » reçue sur cette période.";
            return;
        }

        var segments = new List<ChartSegment>();
        var legend = new List<ChartLegend>();
        var peakName = chart.Seconds switch
        {
            >= 86_400 => "moyenne journalière la plus haute",
            >= 3600 => "moyenne horaire la plus haute",
            _ => "maximum",
        };
        for (var index = 0; index < chart.Curves.Count; index++)
        {
            var curve = chart.Curves[index];
            var brush = Palette[index % Palette.Length];
            foreach (var part in curve.Segments)
            {
                var collection = new PointCollection(part);
                collection.Freeze();
                segments.Add(new ChartSegment(collection, brush, IsDot(part) ? 6 : 2));
            }

            var name = Formats.Component(curve.Component);
            legend.Add(new ChartLegend(
                double.IsNaN(curve.Average)
                    ? $"{name} : aucune mesure valide"
                    : $"{name} : moyenne {Formats.Value(curve.Average, chart.Unit)}, {peakName} {Formats.Value(curve.Maximum, chart.Unit)}",
                brush));
        }

        Segments = segments;
        Legend = legend;
        HasData = true;
        MaximumLabel = Formats.Value(chart.ScaleMaximum, chart.Unit);
        LevelLabel = chart.Seconds switch
        {
            >= 86_400 => "Moyennes journalières.",
            >= 3600 => "Moyennes horaires.",
            _ => string.Create(Formats.French, $"Mesures reçues (une toutes les {chart.Seconds} s)."),
        } + " Une interruption de la courbe signale une période sans mesure valide.";
        Message = string.Empty;
    }

    private static Brush[] CreatePalette(params string[] colors) =>
        colors.Select(color =>
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
            brush.Freeze();
            return (Brush)brush;
        }).ToArray();
}
