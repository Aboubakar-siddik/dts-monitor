using System.Globalization;
using DtsMonitor.Windows.LocalChannel;

namespace DtsMonitor.Agent.Desktop.ViewModels;

/// <summary>Gravité affichée (couleur).</summary>
internal enum Severity
{
    Neutral,
    Good,
    Warning,
    Error,
}

/// <summary>Libellés français de l'interface.</summary>
internal static class Labels
{
    internal static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    public static string Job(string name) => name switch
    {
        "identity" => "Identité et certificat",
        "measurements" => "Mesures (processeur, mémoire, réseau)",
        "volumes" => "Espace des volumes",
        "inventory" => "Inventaire",
        "delivery" => "Envoi au serveur",
        "heartbeat" => "Signe de vie",
        _ => name,
    };

    public static string Outcome(string outcome) => outcome switch
    {
        "NotRun" => "Première exécution à venir",
        "Succeeded" => "OK",
        "Failed" => "Échec",
        "TimedOut" => "Délai dépassé",
        "Cancelled" => "Annulé",
        _ => outcome,
    };

    public static Severity OutcomeSeverity(string outcome, bool hasWarnings, bool overdue) =>
        overdue || outcome is "Failed" or "TimedOut" ? Severity.Error
        : hasWarnings ? Severity.Warning
        : outcome == "Succeeded" ? Severity.Good
        : Severity.Neutral;

    public static string Date(DateTimeOffset moment) => moment.ToLocalTime().ToString("dd/MM/yyyy", French);

    public static string DateTime(DateTimeOffset moment) => moment.ToLocalTime().ToString("dd/MM/yyyy HH:mm", French);

    /// <summary>« il y a 3 min (14:05) » : une donnée ancienne reste datée.</summary>
    public static string Ago(DateTimeOffset moment, DateTimeOffset now)
    {
        var elapsed = now - moment;
        var relative = elapsed switch
        {
            { TotalSeconds: < 60 } => "à l'instant",
            { TotalMinutes: < 60 } => $"il y a {(int)elapsed.TotalMinutes} min",
            { TotalHours: < 24 } => $"il y a {(int)elapsed.TotalHours} h",
            _ => $"il y a {(int)elapsed.TotalDays} j",
        };
        var clock = elapsed.TotalHours < 24 ? moment.ToLocalTime().ToString("HH:mm", French) : DateTime(moment);
        return $"{relative} ({clock})";
    }

    public static string Duration(int seconds) => seconds switch
    {
        < 60 => $"{seconds} s",
        < 3600 => $"{seconds / 60} min",
        _ => $"{seconds / 3600} h",
    };

    /// <summary>Raison d'absence d'une mesure, ou valeur dans son unité.</summary>
    public static string Measurement(MeasurementSeriesView series) => series.Value is { } value
        ? Quantity(value, series.Unit)
        : series.Quality switch
        {
            "warming" => "en préparation (second relevé attendu)",
            "unsupported" => "non disponible sur ce poste",
            "denied" => "accès refusé au service",
            "disabled" => "désactivée",
            "stale" => "valeur trop ancienne",
            _ => "erreur de lecture",
        };

    public static string Quantity(double value, string unit) => unit switch
    {
        "percent" => value.ToString("0.0 '%'", French),
        "bytes" => Bytes(value),
        "bytesPerSecond" => Bytes(value) + "/s",
        "celsius" => value.ToString("0 '°C'", French),
        _ => value.ToString(French),
    };

    public static string Bytes(double bytes) => bytes switch
    {
        >= 1e12 => (bytes / 1e12).ToString("0.0 'To'", French),
        >= 1e9 => (bytes / 1e9).ToString("0.0 'Go'", French),
        >= 1e6 => (bytes / 1e6).ToString("0.0 'Mo'", French),
        >= 1e3 => (bytes / 1e3).ToString("0 'ko'", French),
        _ => bytes.ToString("0 'o'", French),
    };

    public static string Lots(int count) => count == 1 ? "1 lot" : $"{count.ToString("N0", French)} lots";
}
