using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DtsMonitor.Server.Common;
using DtsMonitor.ServerManager.Desktop.Printing;
using DtsMonitor.ServerManager.Desktop.Services;

namespace DtsMonitor.ServerManager.Desktop.ViewModels;

/// <summary>Fenêtre principale : navigation, actualisation périodique, compte à rebours du code d'enrôlement.</summary>
internal sealed partial class MainViewModel : ObservableObject
{
    private readonly TimeProvider _time;
    private int _ticks;

    public MainViewModel(IServiceControl service, IEdgeAdminClient admin, IProvisioner provisioner, ILogReader logs, IClipboard clipboard, EdgePaths paths, TimeProvider time, ILabelPrinter? printer = null)
    {
        _time = time;
        Organizations = new OrganizationContext(admin);
        Parc = new ParcViewModel(admin, Organizations);
        Refusals = new RefusalsViewModel(admin, time);
        Setup = new SetupViewModel(provisioner, service, admin, paths, time);
        Status = new StatusViewModel(service, admin, clipboard, () => Setup.IsConfigured);
        Enroll = new EnrollViewModel(admin, clipboard, time);
        Devices = new DevicesViewModel(admin, time, printer);
        Alerts = new AlertsViewModel(admin, time);
        Rules = new RulesViewModel(admin);
        Log = new LogViewModel(logs);
        Setup.Completed += async (_, _) =>
        {
            await RefreshAsync();
            CurrentPage = Enroll;
        };
        Organizations.Changed += async (_, _) => await OnOrganizationChangedAsync();
        Refusals.EnrollRequested += async (_, _) => await NavigateAsync("enroll");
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

    /// <summary>Organisation courante (barre latérale), partagée par les écrans.</summary>
    public OrganizationContext Organizations { get; }

    public ParcViewModel Parc { get; }

    public RefusalsViewModel Refusals { get; }

    /// <summary>Version du gestionnaire (assemblage), affichée en pied de barre latérale.</summary>
    public static string Version { get; } = typeof(MainViewModel).Assembly.GetName().Version is { } version
        ? $"{version.Major}.{version.Minor}.{version.Build}"
        : "?";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStatusPage), nameof(IsEnrollPage), nameof(IsDevicesPage), nameof(IsSetupPage), nameof(IsLogPage), nameof(IsAlertsPage), nameof(IsRulesPage), nameof(IsParcPage), nameof(IsRefusalsPage))]
    public partial object CurrentPage { get; set; }

    public bool IsStatusPage => CurrentPage == Status;

    public bool IsEnrollPage => CurrentPage == Enroll;

    public bool IsDevicesPage => CurrentPage == Devices;

    public bool IsSetupPage => CurrentPage == Setup;

    public bool IsLogPage => CurrentPage == Log;

    public bool IsAlertsPage => CurrentPage == Alerts;

    public bool IsRulesPage => CurrentPage == Rules;

    public bool IsParcPage => CurrentPage == Parc;

    public bool IsRefusalsPage => CurrentPage == Refusals;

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
        if (Setup.IsConfigured)
        {
            await Organizations.RefreshAsync(Status.OrganizationId);
        }

        if (CurrentPage == Refusals)
        {
            await Refusals.RefreshAsync();
        }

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

        Footer = $"Actualisé à {_time.GetLocalNow():HH:mm:ss} · gestionnaire {Version}";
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
            "parc" => Parc,
            "refusals" => Refusals,
            _ => Status,
        };
        // Pas d'actualisation périodique de ces écrans : une saisie en cours ne doit pas être effacée.
        if (CurrentPage == Rules)
        {
            await Rules.RefreshAsync();
        }
        else if (CurrentPage == Parc)
        {
            await Parc.RefreshAsync();
        }
        else if (CurrentPage == Enroll)
        {
            await Enroll.RefreshAsync();
        }

        await RefreshAsync();
    }

    /// <summary>Organisation changée dans la barre latérale : l'écran affiché est relu pour cette organisation.</summary>
    private async Task OnOrganizationChangedAsync()
    {
        if (CurrentPage == Devices)
        {
            await Devices.ResetAsync();
        }
        else if (CurrentPage == Parc)
        {
            await Parc.RefreshAsync();
        }
        else if (CurrentPage == Enroll)
        {
            Enroll.PrepareFor(null);
            await Enroll.RefreshAsync();
        }
        else if (CurrentPage == Rules)
        {
            await Rules.RefreshAsync();
        }
        else if (CurrentPage == Alerts)
        {
            await Alerts.RefreshAsync();
        }

        if (CurrentPage != Alerts && Setup.IsConfigured)
        {
            await Alerts.RefreshCountAsync();
        }
    }
}
