using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DtsMonitor.Server.Common;
using DtsMonitor.ServerManager.Desktop.Services;

namespace DtsMonitor.ServerManager.Desktop.ViewModels;

/// <summary>Fenêtre principale : navigation, actualisation périodique, compte à rebours du code d'enrôlement.</summary>
internal sealed partial class MainViewModel : ObservableObject
{
    private readonly TimeProvider _time;
    private int _ticks;

    public MainViewModel(IServiceControl service, IEdgeAdminClient admin, IProvisioner provisioner, ILogReader logs, IClipboard clipboard, EdgePaths paths, TimeProvider time)
    {
        _time = time;
        Setup = new SetupViewModel(provisioner, service, admin, paths, time);
        Status = new StatusViewModel(service, admin, clipboard, () => Setup.IsConfigured);
        Enroll = new EnrollViewModel(admin, clipboard, time);
        Devices = new DevicesViewModel(admin, time);
        Alerts = new AlertsViewModel(admin, time);
        Rules = new RulesViewModel(admin);
        Log = new LogViewModel(logs);
        Setup.Completed += async (_, _) =>
        {
            await RefreshAsync();
            CurrentPage = Enroll;
        };
        CurrentPage = Setup.IsConfigured ? Status : Setup;
        Footer = string.Empty;
    }

    public StatusViewModel Status { get; }

    public EnrollViewModel Enroll { get; }

    public DevicesViewModel Devices { get; }

    public SetupViewModel Setup { get; }

    public LogViewModel Log { get; }

    public AlertsViewModel Alerts { get; }

    public RulesViewModel Rules { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStatusPage), nameof(IsEnrollPage), nameof(IsDevicesPage), nameof(IsSetupPage), nameof(IsLogPage), nameof(IsAlertsPage), nameof(IsRulesPage))]
    public partial object CurrentPage { get; set; }

    public bool IsStatusPage => CurrentPage == Status;

    public bool IsEnrollPage => CurrentPage == Enroll;

    public bool IsDevicesPage => CurrentPage == Devices;

    public bool IsSetupPage => CurrentPage == Setup;

    public bool IsLogPage => CurrentPage == Log;

    public bool IsAlertsPage => CurrentPage == Alerts;

    public bool IsRulesPage => CurrentPage == Rules;

    [ObservableProperty]
    public partial string Footer { get; set; }

    /// <summary>Appelé chaque seconde : compte à rebours ; actualisation de la page visible toutes les 5 s.</summary>
    public async Task TickAsync()
    {
        Enroll.Tick();
        if (++_ticks % 5 == 0)
        {
            await RefreshAsync();
        }
    }

    [RelayCommand]
    public async Task RefreshAsync()
    {
        await Status.RefreshAsync();
        if (CurrentPage == Devices)
        {
            await Devices.RefreshAsync();
        }
        else if (CurrentPage == Log)
        {
            Log.Refresh();
        }

        if (CurrentPage == Alerts)
        {
            await Alerts.RefreshAsync();
        }
        else if (Setup.IsConfigured)
        {
            await Alerts.RefreshCountAsync();
        }

        Footer = $"Actualisé à {_time.GetLocalNow():HH:mm:ss} · gestionnaire 0.5.3";
    }

    [RelayCommand]
    private async Task NavigateAsync(string page)
    {
        CurrentPage = page switch
        {
            "enroll" => Enroll,
            "devices" => Devices,
            "setup" => Setup,
            "log" => Log,
            "alerts" => Alerts,
            "rules" => Rules,
            _ => Status,
        };
        if (CurrentPage == Rules)
        {
            // Pas d'actualisation périodique des règles : une saisie en cours ne doit pas être effacée.
            await Rules.RefreshAsync();
        }

        await RefreshAsync();
    }
}
