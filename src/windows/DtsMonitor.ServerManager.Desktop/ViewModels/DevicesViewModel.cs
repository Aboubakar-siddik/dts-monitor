using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DtsMonitor.ServerManager.Desktop.Services;

namespace DtsMonitor.ServerManager.Desktop.ViewModels;

/// <summary>Ligne de la liste des postes.</summary>
internal sealed record DeviceRow(string InstallationId, string Number, string Name, string Group, string StateLabel, Severity Severity, string LastSeen, string Version, string HealthLabel = "", Severity HealthSeverity = Severity.Good);

/// <summary>Écran « Postes » : liste, fiche du poste sélectionné, révocation.</summary>
internal sealed partial class DevicesViewModel(IEdgeAdminClient admin, TimeProvider time) : ObservableObject
{
    private bool _refreshing;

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
        var rows = installations.Select(item =>
        {
            var (label, severity) = Formats.Presence(item, now);
            var (health, healthSeverity) = Formats.Health(item);
            return new DeviceRow(item.InstallationId, item.AssetNumber, item.AssetName, item.GroupName, label, severity, Formats.Ago(item.LastSeenAt, now), item.AgentVersion, health, healthSeverity);
        }).ToList();

        // Mise à jour sur place : seules les lignes modifiées sont remplacées, la sélection et la fiche sont conservées.
        _refreshing = true;
        try
        {
            for (var index = 0; index < rows.Count; index++)
            {
                if (index >= Items.Count)
                {
                    Items.Add(rows[index]);
                }
                else if (Items[index] != rows[index])
                {
                    Items[index] = rows[index];
                }
            }

            while (Items.Count > rows.Count)
            {
                Items.RemoveAt(Items.Count - 1);
            }

            Selected = Items.FirstOrDefault(row => row.InstallationId == selectedId) ?? Items.FirstOrDefault();
        }
        finally
        {
            _refreshing = false;
        }

        var online = installations.Count(item => item.State == "online");
        var alerting = installations.Count(item => item.ActiveIncidents > 0);
        Summary = installations.Count == 0
            ? "Aucun poste enrôlé : créez un code dans « Enrôler un poste »."
            : $"{installations.Count} poste(s) · {online} en ligne" + (alerting > 0 ? $" · {alerting} en alerte" : string.Empty);

        if (Selected is null)
        {
            Detail = null;
        }
        else if (Detail?.InstallationId != Selected.InstallationId)
        {
            await LoadDetailAsync(Selected.InstallationId);
        }
        else
        {
            await RefreshDetailAsync(Detail);
        }
    }

    /// <summary>Actualise la fiche affichée sans la recréer ; les courbes sont relues au plus une fois par minute.</summary>
    private async Task RefreshDetailAsync(DeviceDetailViewModel view)
    {
        try
        {
            view.Update(await admin.GetInstallationAsync(view.InstallationId, CancellationToken.None));
            view.SetIncidents(await admin.GetIncidentsAsync(true, view.AssetId, CancellationToken.None));
        }
        catch (EdgeAdminException failure)
        {
            Message = failure.Message;
            return;
        }

        await view.History.RefreshIfDueAsync();
    }

    partial void OnSelectedChanged(DeviceRow? value)
    {
        if (_refreshing)
        {
            return;
        }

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
            view.SetIncidents(await admin.GetIncidentsAsync(true, view.AssetId, CancellationToken.None));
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
