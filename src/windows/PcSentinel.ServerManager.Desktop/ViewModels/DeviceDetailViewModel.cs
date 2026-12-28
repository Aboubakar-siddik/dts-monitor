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

    public DeviceDetailViewModel(InstallationDetail detail, IEdgeAdminClient admin, TimeProvider time)
    {
        _admin = admin;
        var item = detail.Installation;
        var now = time.GetUtcNow();
        InstallationId = item.InstallationId;
        Title = $"{item.AssetNumber} — {item.AssetName}";
        (StateLabel, Severity) = Formats.Device(item.State);
        IsActive = item.Status == "active";
        History = new HistoryViewModel(admin, item.AssetId, time);
        Identity =
        [
            new("Numéro de série", item.SerialNumber ?? "non transmis"),
            new("Groupe", item.GroupName),
            new("Version de l'agent", item.AgentVersion),
            new("Enrôlé le", Formats.DateTime(item.EnrolledAt)),
            new("Dernier signe de vie", Formats.Ago(item.LastSeenAt, now)),
            new("Dernier inventaire", Formats.Ago(item.LastInventoryAt, now)),
            new("Certificat valide jusqu'au", Formats.Date(item.CertificateExpiresAt)),
        ];
        Hardware = detail.Inventory?.Components.Select(component => new DetailLine(Formats.Component(component.Kind), Describe(component))).ToList() ?? [];
        Network = detail.Inventory?.NetworkInterfaces
            .Select(network => new DetailLine(network.Name, string.Join(" · ", new[] { network.Mac, string.Join(", ", network.Addresses) }.Where(part => !string.IsNullOrEmpty(part)))))
            .ToList() ?? [];
        Measurements = detail.LatestMeasurements
            .Select(measurement => new DetailLine($"{Formats.Metric(measurement.Metric)} ({measurement.Component})", Formats.MeasurementValue(measurement)))
            .ToList();
        var software = detail.Inventory?.Software ?? [];
        Software = software.Select(entry => new DetailLine(entry.Name, entry.Version ?? string.Empty)).ToList();
        SoftwareSummary = detail.Inventory is null
            ? "Inventaire pas encore reçu."
            : $"{software.Count(entry => entry.Kind == "software")} logiciel(s), {software.Count(entry => entry.Kind == "service")} service(s), {software.Count(entry => entry.Kind == "driver")} pilote(s) · relevé {Formats.Ago(detail.Inventory.ObservedAt, now)}";
    }

    /// <summary>Le poste vient d'être révoqué.</summary>
    public event EventHandler? Revoked;

    public string InstallationId { get; }

    public string Title { get; }

    public string StateLabel { get; }

    public Severity Severity { get; }

    public bool IsActive { get; }

    public IReadOnlyList<DetailLine> Identity { get; }

    public IReadOnlyList<DetailLine> Hardware { get; }

    public IReadOnlyList<DetailLine> Network { get; }

    public IReadOnlyList<DetailLine> Software { get; }

    public string SoftwareSummary { get; }

    public IReadOnlyList<DetailLine> Measurements { get; }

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
