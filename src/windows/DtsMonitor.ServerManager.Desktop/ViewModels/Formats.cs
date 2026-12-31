using System.Globalization;
using DtsMonitor.ServerManager.Desktop.Services;

namespace DtsMonitor.ServerManager.Desktop.ViewModels;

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
        "delayed" => ("En retard", Severity.Warning),
        "offline" => ("Hors ligne", Severity.Warning),
        "suspended" => ("En veille", Severity.Neutral),
        "shutdown" => ("Arrêté", Severity.Neutral),
        "revoked" => ("Révoqué", Severity.Error),
        "retired" => ("Retiré", Severity.Neutral),
        _ => ("Jamais vu", Severity.Neutral),
    };

    /// <summary>État de présence avec l'heure de l'annonce de veille ou d'arrêt (« En veille depuis 10:42 »).</summary>
    public static (string Label, Severity Severity) Presence(InstallationSummary item, DateTimeOffset now)
    {
        var (label, severity) = Device(item.State);
        if (item.State is "suspended" or "shutdown" && item.AnnouncedAt is { } announced)
        {
            var local = announced.ToLocalTime();
            var sameDay = local.Date == now.ToLocalTime().Date;
            label += " depuis " + local.ToString(sameDay ? "HH:mm" : "dd/MM HH:mm", French);
        }

        return (label, severity);
    }

    /// <summary>État affiché d'un poste du parc (lot 5.5) : réformé, sans agent ou présence de son agent.</summary>
    public static (string Label, Severity Severity) Presence(AssetItem item, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Lifecycle == "retired")
        {
            return ("Réformé", Severity.Neutral);
        }

        if (item.Agent == "notEnrolled")
        {
            return ("Sans agent", Severity.Neutral);
        }

        var (label, severity) = Device(item.Agent);
        if (item.Agent is "suspended" or "shutdown" && item.AnnouncedAt is { } announced)
        {
            var local = announced.ToLocalTime();
            var sameDay = local.Date == now.ToLocalTime().Date;
            label += " depuis " + local.ToString(sameDay ? "HH:mm" : "dd/MM HH:mm", French);
        }

        return (label, severity);
    }

    /// <summary>Santé d'un poste du parc : incidents ouverts ou pris en charge.</summary>
    public static (string Label, Severity Severity) Health(AssetItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Health switch
        {
            "critical" => ($"{item.ActiveIncidents} alerte(s) dont critique", Severity.Error),
            "warning" => ($"{item.ActiveIncidents} alerte(s)", Severity.Warning),
            _ => (string.Empty, Severity.Good),
        };
    }

    /// <summary>Cycle de vie du matériel (ADR 0016, O6).</summary>
    public static string Lifecycle(string lifecycle) => lifecycle switch
    {
        "inService" => "En service",
        "inStock" => "En stock",
        "maintenance" => "En maintenance",
        "retired" => "Réformé",
        _ => lifecycle,
    };

    /// <summary>Motif d'un refus (agents inconnus).</summary>
    public static string RefusalReason(string reason) => reason switch
    {
        "codeUnknown" => "code d'enrôlement inconnu",
        "codeExpired" => "code d'enrôlement expiré",
        "codeUsed" => "code d'enrôlement déjà utilisé",
        "tooManyAttempts" => "trop de tentatives",
        "invalidRequest" => "demande non conforme",
        "unknownAuthority" => "certificat absent ou d'une autre autorité",
        "certificateRevoked" => "installation révoquée",
        "certificateExpired" => "certificat expiré",
        "assetRetired" => "poste réformé",
        _ => reason,
    };

    /// <summary>Ligne lisible de l'historique d'un poste (renommage, cycle de vie, étiquette QR…).</summary>
    public static string AssetEvent(AssetEventItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        string Value(string key) => item.Detail.TryGetValue(key, out var value) ? value : string.Empty;
        var text = item.Kind switch
        {
            "registered" => $"Enregistré sous le numéro {Value("to")}",
            "renamed" => $"Renommé de « {Value("from")} » en « {Value("to")} »",
            "lifecycle" => "Cycle de vie : " + Lifecycle(Value("lifecycle"))
                + (item.Detail.TryGetValue("maintenanceUntil", out var until) && DateTimeOffset.TryParse(until, French, DateTimeStyles.AssumeUniversal, out var end)
                    ? $" jusqu'au {DateTime(end)}"
                    : string.Empty),
            "labelIssued" => $"Étiquette QR émise ({Value("reference")})",
            "labelReplaced" => $"Étiquette QR remplacée ({Value("to")}), l'ancienne est annulée",
            "reenrolled" => "Réenrôlé : nouvel agent installé",
            _ => item.Kind,
        };
        return item.Reason is { Length: > 0 } reason ? $"{text} — {reason}" : text;
    }

    /// <summary>Santé d'un poste : incidents ouverts ou pris en charge.</summary>
    public static (string Label, Severity Severity) Health(InstallationSummary item) => item.Health switch
    {
        "critical" => ($"{item.ActiveIncidents} alerte(s) dont critique", Severity.Error),
        "warning" => ($"{item.ActiveIncidents} alerte(s)", Severity.Warning),
        _ => (string.Empty, Severity.Good),
    };

    public static (string Label, Severity Severity) IncidentSeverity(string severity) =>
        severity == "critical" ? ("Critique", Severity.Error) : ("Alerte", Severity.Warning);

    public static string IncidentState(string state) => state switch
    {
        "open" => "Ouvert",
        "acknowledged" => "Pris en charge",
        "resolved" => "Rétabli",
        "closed" => "Clos",
        _ => state,
    };

    /// <summary>Composant d'un incident lisible ; vide quand l'incident concerne le poste entier (« system », « agent »).</summary>
    public static string IncidentComponent(string component) =>
        component is "system" or "agent" or "" ? string.Empty : component;

    public static string Actor(string actor) => actor switch
    {
        "server" => "Serveur",
        "localAdministrator" => "Administrateur local",
        _ => "Utilisateur",
    };

    public static string Category(string category) => category switch
    {
        "cpu" => "Processeur",
        "memory" => "Mémoire",
        "disk" => "Disque",
        "smart" => "SMART",
        "temperature" => "Température",
        "service" => "Service",
        "network" => "Réseau",
        "contact" => "Contact",
        _ => category,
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
