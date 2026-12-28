using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PcSentinel.ServerManager.Desktop.Services;

namespace PcSentinel.ServerManager.Desktop.ViewModels;

/// <summary>Ligne de la liste des postes.</summary>
internal sealed record DeviceRow(string InstallationId, string Number, string Name, string Group, string StateLabel, Severity Severity, string LastSeen, string Version);

/// <summary>Écran « Postes » : liste, fiche du poste sélectionné, révocation.</summary>
internal sealed partial class DevicesViewModel(IEdgeAdminClient admin, TimeProvider time) : ObservableObject
{
    [ObservableProperty]
    public partial string Summary { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Message { get; set; } = string.Empty;

    [ObservableProperty]
    public partial DeviceRow? Selected { get; set; }

    [ObservableProperty]
    public partial DeviceDetailViewModel? Detail { get; set; }

    public ObservableCollection<DeviceRow> Items { get; } = [];

    public async Task RefreshAsync()
    {
        IReadOnlyList<InstallationSummary> installations;
        try
        {
            installations = await admin.GetInstallationsAsync(CancellationToken.None);
            Message = string.Empty;
        }
        catch (EdgeAdminException failure)
        {
            Message = failure.Message;
            return;
        }

        var now = time.GetUtcNow();
        var selectedId = Selected?.InstallationId;
        Items.Clear();
        foreach (var item in installations)
        {
            var (label, severity) = Formats.Device(item.State);
            Items.Add(new DeviceRow(item.InstallationId, item.AssetNumber, item.AssetName, item.GroupName, label, severity, Formats.Ago(item.LastSeenAt, now), item.AgentVersion));
        }

        var online = installations.Count(item => item.State == "online");
        Summary = installations.Count == 0
            ? "Aucun poste enrôlé : créez un code dans « Enrôler un poste »."
            : $"{installations.Count} poste(s) · {online} en ligne";
        Selected = Items.FirstOrDefault(row => row.InstallationId == selectedId) ?? Items.FirstOrDefault();
    }

    partial void OnSelectedChanged(DeviceRow? value)
    {
        if (value is null)
        {
            Detail = null;
            return;
        }

        if (Detail?.InstallationId != value.InstallationId)
        {
            _ = LoadDetailAsync(value.InstallationId);
        }
    }

    public async Task LoadDetailAsync(string installationId)
    {
        try
        {
            var detail = await admin.GetInstallationAsync(installationId, CancellationToken.None);
            var view = new DeviceDetailViewModel(detail, admin, time);
            view.Revoked += async (_, _) => await RefreshAsync();
            Detail = view;
            await view.History.LoadAsync();
        }
        catch (EdgeAdminException failure)
        {
            Message = failure.Message;
        }
    }

    [RelayCommand]
    private Task ReloadAsync() => RefreshAsync();
}
