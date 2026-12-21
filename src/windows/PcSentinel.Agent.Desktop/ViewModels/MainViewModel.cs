using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PcSentinel.Agent.Desktop.Services;
using PcSentinel.Windows.LocalChannel;

namespace PcSentinel.Agent.Desktop.ViewModels;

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
        Enrollment = new EnrollmentViewModel(connection, elevation);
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

    public EnrollmentViewModel Enrollment { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsHomePage), nameof(IsDiagnosticPage), nameof(IsEnrollmentPage))]
    public partial object CurrentPage { get; set; }

    public bool IsHomePage => CurrentPage == Home;

    public bool IsDiagnosticPage => CurrentPage == Diagnostic;

    public bool IsEnrollmentPage => CurrentPage == Enrollment;

    [ObservableProperty]
    public partial bool IsServiceAvailable { get; set; }

    [ObservableProperty]
    public partial string Footer { get; set; }

    /// <summary>Résumé pour l'info-bulle de l'icône de notification (63 caractères au plus).</summary>
    public string TrayText => Home.Headline.Length <= 50 ? $"PC Sentinel · {Home.Headline}" : "PC Sentinel";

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
            IsServiceAvailable = true;
            Footer = $"Actualisé à {now.ToLocalTime():HH:mm:ss} · agent {status.ServiceVersion}";
        }
        catch (LocalChannelException unavailable)
        {
            Home.ShowUnavailable(unavailable.Message);
            Diagnostic.ShowUnavailable(unavailable.Message);
            Enrollment.ShowUnavailable();
            IsServiceAvailable = false;
            Footer = $"Service injoignable à {now.ToLocalTime():HH:mm:ss}";
        }

        OnPropertyChanged(nameof(TrayText));
    }

    [RelayCommand]
    private void Navigate(string page)
    {
        CurrentPage = page switch
        {
            "diagnostic" => Diagnostic,
            "enrollment" => Enrollment,
            _ => Home,
        };
    }
}
