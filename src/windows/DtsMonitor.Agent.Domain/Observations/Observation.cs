namespace DtsMonitor.Agent.Domain.Observations;

/// <summary>
/// Mesure datée d'un indicateur pour un composant. Créée uniquement par <see cref="Valid"/> ou
/// <see cref="Unavailable"/>, ce qui garantit qu'une valeur n'existe que pour une mesure valide.
/// </summary>
public sealed record Observation
{
    /// <summary>Longueur maximale du repère de composant (contrat d'échange).</summary>
    public const int MaxComponentLength = 100;

    private Observation(Metric metric, string component, DateTimeOffset measuredAt, ObservationQuality quality, double? value)
    {
        Metric = metric;
        Component = component;
        MeasuredAt = measuredAt;
        Quality = quality;
        Value = value;
    }

    /// <summary>Indicateur mesuré.</summary>
    public Metric Metric { get; }

    /// <summary>Repère du composant mesuré (par exemple « system », « C: », nom d'interface).</summary>
    public string Component { get; }

    /// <summary>Date de mesure en UTC, fournie par l'agent.</summary>
    public DateTimeOffset MeasuredAt { get; }

    /// <summary>Unité imposée par l'indicateur.</summary>
    public MeasurementUnit Unit => MetricCatalog.UnitOf(Metric);

    /// <summary>Qualité de l'observation.</summary>
    public ObservationQuality Quality { get; }

    /// <summary>Valeur mesurée ; absente si la qualité n'est pas <see cref="ObservationQuality.Valid"/>.</summary>
    public double? Value { get; }

    /// <summary>Crée une observation valide.</summary>
    /// <param name="metric">Indicateur.</param>
    /// <param name="component">Repère du composant.</param>
    /// <param name="measuredAt">Date de mesure en UTC.</param>
    /// <param name="value">Valeur finie respectant les bornes de l'unité.</param>
    /// <returns>Observation valide.</returns>
    /// <exception cref="ArgumentException">Composant ou date invalides.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Valeur non finie ou hors bornes.</exception>
    public static Observation Valid(Metric metric, string component, DateTimeOffset measuredAt, double value)
    {
        var unit = MetricCatalog.UnitOf(metric);
        if (!MetricCatalog.IsWithinRange(metric, value))
        {
            throw new ArgumentOutOfRangeException(nameof(value), value, $"Valeur hors bornes pour l'unité {unit}.");
        }

        return new Observation(metric, NormalizeComponent(component), EnsureUtc(measuredAt), ObservationQuality.Valid, value);
    }

    /// <summary>Crée une observation sans valeur, avec la raison de son indisponibilité.</summary>
    /// <param name="metric">Indicateur.</param>
    /// <param name="component">Repère du composant.</param>
    /// <param name="measuredAt">Date de la tentative de mesure en UTC.</param>
    /// <param name="quality">Raison de l'indisponibilité ; ne peut pas être <see cref="ObservationQuality.Valid"/>.</param>
    /// <returns>Observation sans valeur.</returns>
    /// <exception cref="ArgumentException">Qualité valide, composant ou date invalides.</exception>
    public static Observation Unavailable(Metric metric, string component, DateTimeOffset measuredAt, ObservationQuality quality)
    {
        _ = MetricCatalog.UnitOf(metric);
        if (quality == ObservationQuality.Valid || !Enum.IsDefined(quality))
        {
            throw new ArgumentException("Une observation indisponible doit préciser la raison de l'absence de valeur.", nameof(quality));
        }

        return new Observation(metric, NormalizeComponent(component), EnsureUtc(measuredAt), quality, null);
    }

    private static string NormalizeComponent(string component)
    {
        var trimmed = component?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            throw new ArgumentException("Le repère du composant est obligatoire.", nameof(component));
        }

        if (trimmed.Length > MaxComponentLength)
        {
            throw new ArgumentException($"Le repère du composant dépasse {MaxComponentLength} caractères.", nameof(component));
        }

        return trimmed;
    }

    internal static DateTimeOffset EnsureUtc(DateTimeOffset moment, string parameterName = "measuredAt")
    {
        if (moment == default || moment.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("La date doit être renseignée et exprimée en UTC.", parameterName);
        }

        return moment;
    }
}
