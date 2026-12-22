using System.Windows;
using System.Windows.Threading;
using PcSentinel.ServerManager.Desktop.Services;
using PcSentinel.ServerManager.Desktop.ViewModels;

namespace PcSentinel.ServerManager.Desktop;

/// <summary>Point d'entrée de « PC Sentinel — Serveur » (gestionnaire graphique du serveur local, ADR 0012).</summary>
internal sealed partial class App : IDisposable
{
    private EdgeAdminClient? _admin;
    private DispatcherTimer? _timer;

    public void Dispose()
    {
        _timer?.Stop();
        _admin?.Dispose();
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var environment = ManagerEnvironment.Current;
        _admin = new EdgeAdminClient(environment.Paths);
        var viewModel = new MainViewModel(
            new WindowsServiceControl(),
            _admin,
            new NodeProvisioner(environment),
            new FileLogReader(environment.Paths),
            new WindowsClipboard(),
            environment.Paths,
            TimeProvider.System);
        MainWindow = new MainWindow { DataContext = viewModel };
        MainWindow.Show();
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += async (_, _) => await viewModel.TickAsync();
        _timer.Start();
        await viewModel.RefreshAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Dispose();
        base.OnExit(e);
    }
}
