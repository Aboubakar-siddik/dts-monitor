using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DtsMonitor.Agent.Desktop.Services;
using DtsMonitor.Windows.LocalChannel;

namespace DtsMonitor.Agent.Desktop.ViewModels;

/// <summary>Fenêtre principale : navigation et actualisation de l'état par le canal local.</summary>
internal sealed partial class MainViewModel : ObservableObject
{
    private readonly IAgentConnection _connection;
    private readonly TimeProvider _timeProvider;

    public MainViewModel(IAgentConnection connection, IElevation elevation, TimeProvider timeProvider)
    {
        _connection = connection;
        _timeProvider = timeProvider;
        Home = new HomeViewModel();
        Diagnostic = new DiagnosticViewModel();
        Performance = new PerformanceViewModel();
        Settings = new SettingsViewModel();
        Enrollment = new EnrollmentViewModel(connection, elevation);
        Settings.ChangeServerRequested += (_, _) => CurrentPage = Enrollment;
        Enrollment.Enrolled += async (_, _) =>
        {
            await RefreshAsync();
            CurrentPage = Home;
        };
        CurrentPage = Home;
        Footer = string.Empty;
    }

    public HomeViewModel Home { get; }

    public DiagnosticViewModel Diagnostic { get; }

    public PerformanceViewModel Performance { get; }

    public SettingsViewModel Settings { get; }

    public EnrollmentViewModel Enrollment { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHomePage), nameof(IsPerformancePage), nameof(IsDiagnosticPage), nameof(IsSettingsPage), nameof(IsEnrollmentPage))]
    public partial object CurrentPage { get; set; }

    public bool IsHomePage => CurrentPage == Home;

    public bool IsPerformancePage => CurrentPage == Performance;

    public bool IsDiagnosticPage => CurrentPage == Diagnostic;

    public bool IsSettingsPage => CurrentPage == Settings;

    public bool IsEnrollmentPage => CurrentPage == Enrollment;

    [ObservableProperty]
    public partial bool IsServiceAvailable { get; set; }

    [ObservableProperty]
    public partial string Footer { get; set; }

    /// <summary>Résumé pour l'info-bulle de l'icône de notification (63 caractères au plus).</summary>
    public string TrayText => Home.Headline.Length <= 50 ? $"DTS Monitor · {Home.Headline}" : "DTS Monitor";

    [RelayCommand]
    public async Task RefreshAsync()
    {
        var now = _timeProvider.GetUtcNow();
        try
        {
            var status = await _connection.GetStatusAsync(CancellationToken.None);
            Home.Update(status, now);
            Diagnostic.Update(status);
            Enrollment.UpdateContext(status);
            Settings.Update(status);
            if (CurrentPage == Performance)
            {
                Performance.Update(await _connection.GetMeasurementsAsync(CancellationToken.None), status.Installation is { Status: "Active" }, now);
            }

            IsServiceAvailable = true;
            Footer = $"Actualisé à {now.ToLocalTime():HH:mm:ss} · agent {status.ServiceVersion}";
        }
        catch (LocalChannelException unavailable)
        {
            Home.ShowUnavailable(unavailable.Message);
            Diagnostic.ShowUnavailable(unavailable.Message);
            Enrollment.ShowUnavailable();
            Performance.ShowUnavailable(unavailable.Message);
            Settings.ShowUnavailable(unavailable.Message);
            IsServiceAvailable = false;
            Footer = $"Service injoignable à {now.ToLocalTime():HH:mm:ss}";
        }

        OnPropertyChanged(nameof(TrayText));
    }

    [RelayCommand]
    private async Task NavigateAsync(string page)
    {
        CurrentPage = page switch
        {
            "performance" => Performance,
            "diagnostic" => Diagnostic,
            "settings" => Settings,
            "enrollment" => Enrollment,
            _ => Home,
        };
        if (CurrentPage == Performance)
        {
            await RefreshAsync();
        }
    }
}
