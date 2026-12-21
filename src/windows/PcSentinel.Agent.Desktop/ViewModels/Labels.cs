using System.Globalization;

namespace PcSentinel.Agent.Desktop.ViewModels;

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
    private static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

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

    public static string Lots(int count) => count == 1 ? "1 lot" : $"{count.ToString("N0", French)} lots";
}
