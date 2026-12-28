using System.Globalization;
using PcSentinel.ServerManager.Desktop.Services;

namespace PcSentinel.ServerManager.Desktop.ViewModels;

/// <summary>Gravité affichée (couleur).</summary>
internal enum Severity
{
    Neutral,
    Good,
    Warning,
    Error,
}

/// <summary>Libellés et formats français de l'interface.</summary>
internal static class Formats
{
    public static readonly CultureInfo French = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>Empreinte groupée par 4 caractères pour la lecture ; les espaces sont acceptés par l'agent.</summary>
    public static string Fingerprint(string hex) =>
        string.Join(' ', Enumerable.Range(0, hex.Length / 4).Select(index => hex.Substring(index * 4, 4)));

    /// <summary>Adresse à saisir sur l'agent (sans « https:// » ni barre finale).</summary>
    public static string AgentAddress(string url) =>
        url.Replace("https://", string.Empty, StringComparison.OrdinalIgnoreCase).TrimEnd('/');

    public static (string Label, Severity Severity) Service(ServiceState state) => state switch
    {
        ServiceState.Running => ("En marche", Severity.Good),
        ServiceState.Starting => ("Démarrage en cours", Severity.Warning),
        ServiceState.Stopping => ("Arrêt en cours", Severity.Warning),
        ServiceState.Stopped => ("Arrêté", Severity.Error),
        _ => ("Non installé", Severity.Error),
    };

    public static (string Label, Severity Severity) Device(string state) => state switch
    {
        "online" => ("En ligne", Severity.Good),
        "offline" => ("Hors ligne", Severity.Warning),
        "revoked" => ("Révoqué", Severity.Error),
        "retired" => ("Retiré", Severity.Neutral),
        _ => ("Jamais vu", Severity.Neutral),
    };

    /// <summary>Durée écoulée lisible (« il y a 3 min »).</summary>
    public static string Ago(DateTimeOffset? at, DateTimeOffset now)
    {
        if (at is not { } moment)
        {
            return "jamais";
        }

        var elapsed = now - moment;
        return elapsed.TotalSeconds switch
        {
            < 60 => "à l'instant",
            < 3600 => $"il y a {(int)elapsed.TotalMinutes} min",
            < 86_400 => $"il y a {(int)elapsed.TotalHours} h",
            _ => $"le {moment.ToLocalTime().ToString("dd/MM/yyyy HH:mm", French)}",
        };
    }

    public static string Date(DateTimeOffset? at) => at?.ToLocalTime().ToString("dd/MM/yyyy", French) ?? "—";

    public static string DateTime(DateTimeOffset at) => at.ToLocalTime().ToString("dd/MM/yyyy HH:mm", French);

    public static string Bytes(double bytes) => bytes switch
    {
        >= 1e12 => (bytes / 1e12).ToString("0.0 'To'", French),
        >= 1e9 => (bytes / 1e9).ToString("0.0 'Go'", French),
        >= 1e6 => (bytes / 1e6).ToString("0.0 'Mo'", French),
        >= 1e3 => (bytes / 1e3).ToString("0 'ko'", French),
        _ => bytes.ToString("0 'o'", French),
    };

    public static string Component(string kind) => kind switch
    {
        "system" => "Système",
        "cpu" => "Processeur",
        "memory" => "Mémoire",
        "board" => "Carte mère / BIOS",
        "gpu" => "Carte graphique",
        "disk" => "Disque",
        "volume" => "Volume",
        _ => kind,
    };

    public static string Metric(string metric) => metric switch
    {
        "cpu.usage" => "Processeur",
        "memory.used" => "Mémoire utilisée",
        "memory.available" => "Mémoire disponible",
        "volume.free" => "Espace libre",
        "network.rx" => "Réseau reçu",
        "network.tx" => "Réseau envoyé",
        "gpu.usage" => "Carte graphique",
        "temperature" => "Température",
        _ => metric,
    };

    /// <summary>Valeur d'une mesure dans son unité, ou raison de son absence.</summary>
    public static string MeasurementValue(MeasurementItem item)
    {
        if (item.Value is not { } value)
        {
            return item.Quality switch
            {
                "warming" => "en préparation",
                "unsupported" => "non disponible sur ce poste",
                "denied" => "accès refusé",
                "disabled" => "désactivée",
                "stale" => "périmée",
                _ => "erreur de lecture",
            };
        }

        return Value(value, item.Unit);
    }

    /// <summary>Valeur dans son unité (pourcentage, octets, débit, degrés).</summary>
    public static string Value(double value, string unit) => unit switch
    {
        "percent" => value.ToString("0.0 '%'", French),
        "bytes" => Bytes(value),
        "bytesPerSecond" => Bytes(value) + "/s",
        "celsius" => value.ToString("0 '°C'", French),
        _ => value.ToString("0.##", French),
    };
}
