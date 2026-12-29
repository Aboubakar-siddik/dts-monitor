using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PcSentinel.ServerManager.Desktop.Services;

namespace PcSentinel.ServerManager.Desktop.ViewModels;

/// <summary>Ligne libellé / valeur de la fiche.</summary>
internal sealed record DetailLine(string Label, string Value);

/// <summary>Fiche d'un poste : identité, matériel, réseau, logiciels, dernières mesures, révocation.</summary>
internal sealed partial class DeviceDetailViewModel : ObservableObject
{
    private readonly IEdgeAdminClient _admin;
    private readonly TimeProvider _time;

    public DeviceDetailViewModel(InstallationDetail detail, IEdgeAdminClient admin, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(detail);
        _admin = admin;
        _time = time;
        InstallationId = detail.Installation.InstallationId;
        AssetId = detail.Installation.AssetId;
        History = new HistoryViewModel(admin, detail.Installation.AssetId, time);
        Update(detail);
    }

    /// <summary>
    /// Met à jour la fiche sur place (actualisation périodique) : les choix de l'utilisateur (indicateur et période de
    /// l'historique, motif de révocation en cours de saisie) sont conservés.
    /// </summary>
    public void Update(InstallationDetail detail)
    {
        ArgumentNullException.ThrowIfNull(detail);
        var item = detail.Installation;
        var now = _time.GetUtcNow();
        Title = $"{item.AssetNumber} — {item.AssetName}";
        var (stateLabel, severity) = Formats.Presence(item, now);
        StateLabel = stateLabel;
        Severity = severity;
        IsActive = item.Status == "active";
        Identity = Keep(Identity,
        [
            new("Numéro de série", item.SerialNumber ?? "non transmis"),
            new("Groupe", item.GroupName),
            new("Version de l'agent", item.AgentVersion),
            new("Enrôlé le", Formats.DateTime(item.EnrolledAt)),
            new("Dernier signe de vie", Formats.Ago(item.LastSeenAt, now)),
            new("Dernier inventaire", Formats.Ago(item.LastInventoryAt, now)),
            new("Certificat valide jusqu'au", Formats.Date(item.CertificateExpiresAt)),
        ]);
        Hardware = Keep(Hardware, detail.Inventory?.Components.Select(component => new DetailLine(Formats.Component(component.Kind), Describe(component))).ToList() ?? []);
        Network = Keep(Network, detail.Inventory?.NetworkInterfaces
            .Select(network => new DetailLine(network.Name, string.Join(" · ", new[] { network.Mac, string.Join(", ", network.Addresses) }.Where(part => !string.IsNullOrEmpty(part)))))
            .ToList() ?? []);
        Measurements = Keep(Measurements, detail.LatestMeasurements
            .Select(measurement => new DetailLine($"{Formats.Metric(measurement.Metric)} ({measurement.Component})", Formats.MeasurementValue(measurement)))
            .ToList());
        var software = detail.Inventory?.Software ?? [];
        Software = Keep(Software, software.Select(entry => new DetailLine(entry.Name, entry.Version ?? string.Empty)).ToList());
        SoftwareSummary = detail.Inventory is null
            ? "Inventaire pas encore reçu."
            : $"{software.Count(entry => entry.Kind == "software")} logiciel(s), {software.Count(entry => entry.Kind == "service")} service(s), {software.Count(entry => entry.Kind == "driver")} pilote(s) · relevé {Formats.Ago(detail.Inventory.ObservedAt, now)}";
    }

    /// <summary>Le poste vient d'être révoqué.</summary>
    public event EventHandler? Revoked;

    public string InstallationId { get; }

    public string AssetId { get; }

    /// <summary>Incidents non clos du poste (ouverts, pris en charge, rétablis en attente de clôture).</summary>
    [ObservableProperty]
    public partial IReadOnlyList<DetailLine> Incidents { get; private set; } = [];

    [ObservableProperty]
    public partial string IncidentSummary { get; private set; } = "Aucun incident.";

    /// <summary>Met à jour la carte « Incidents ».</summary>
    public void SetIncidents(IReadOnlyList<IncidentItem> incidents)
    {
        ArgumentNullException.ThrowIfNull(incidents);
        var now = _time.GetUtcNow();
        Incidents = Keep(Incidents, incidents
            .Select(incident => new DetailLine(
                $"{Formats.Category(incident.Category)} — {incident.Component}",
                $"{Formats.IncidentSeverity(incident.Severity).Label} · {Formats.IncidentState(incident.State)} · ouvert {Formats.Ago(incident.OpenedAt, now)}"))
            .ToList());
        var active = incidents.Count(incident => incident.State is "open" or "acknowledged");
        IncidentSummary = incidents.Count == 0
            ? "Aucun incident."
            : $"{active} incident(s) actif(s), {incidents.Count - active} rétabli(s) en attente de clôture.";
    }

    [ObservableProperty]
    public partial string Title { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string StateLabel { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial Severity Severity { get; private set; }

    [ObservableProperty]
    public partial bool IsActive { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<DetailLine> Identity { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<DetailLine> Hardware { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<DetailLine> Network { get; private set; } = [];

    [ObservableProperty]
    public partial IReadOnlyList<DetailLine> Software { get; private set; } = [];

    [ObservableProperty]
    public partial string SoftwareSummary { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial IReadOnlyList<DetailLine> Measurements { get; private set; } = [];

    /// <summary>Courbes historiques du poste.</summary>
    public HistoryViewModel History { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConfirmRevokeCommand))]
    public partial string RevocationReason { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsConfirmingRevocation { get; set; }

    [ObservableProperty]
    public partial string Message { get; set; } = string.Empty;

    [RelayCommand]
    private void BeginRevoke() => IsConfirmingRevocation = true;

    [RelayCommand]
    private void CancelRevoke()
    {
        IsConfirmingRevocation = false;
        RevocationReason = string.Empty;
    }

    private bool CanConfirmRevoke() => RevocationReason.Trim().Length is > 0 and <= 180;

    [RelayCommand(CanExecute = nameof(CanConfirmRevoke))]
    private async Task ConfirmRevokeAsync()
    {
        try
        {
            await _admin.RevokeAsync(InstallationId, RevocationReason.Trim(), CancellationToken.None);
            IsConfirmingRevocation = false;
            Message = "Poste révoqué : il ne peut plus transmettre de données. Un nouvel enrôlement sera nécessaire.";
            Revoked?.Invoke(this, EventArgs.Empty);
        }
        catch (EdgeAdminException failure)
        {
            Message = failure.Message;
        }
    }

    /// <summary>Garde la liste affichée si son contenu n'a pas changé (pas de redessin inutile).</summary>
    private static IReadOnlyList<DetailLine> Keep(IReadOnlyList<DetailLine> current, IReadOnlyList<DetailLine> next) =>
        current.SequenceEqual(next) ? current : next;

    private static string Describe(ComponentItem component)
    {
        var parts = new List<string>();
        if (component.Model is { Length: > 0 } model)
        {
            parts.Add(model);
        }

        if (component.Attributes.TryGetValue("manufacturer", out var manufacturer))
        {
            parts.Add(manufacturer);
        }

        if (component.Attributes.TryGetValue("capacityBytes", out var capacity) && double.TryParse(capacity, System.Globalization.CultureInfo.InvariantCulture, out var bytes))
        {
            parts.Add(Formats.Bytes(bytes));
        }

        if (component.Attributes.TryGetValue("cpu.cores", out var cores))
        {
            parts.Add($"{cores} cœurs");
        }

        if (component.Serial is { Length: > 0 } serial)
        {
            parts.Add($"n° {serial}");
        }

        if (component.Health is "degraded" or "critical")
        {
            parts.Add(component.Health == "critical" ? "état critique" : "état dégradé");
        }

        return string.Join(" · ", parts);
    }
}
