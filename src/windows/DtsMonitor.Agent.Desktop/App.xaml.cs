using System.Windows;
using System.Windows.Threading;
using DtsMonitor.Agent.Desktop.Services;
using DtsMonitor.Agent.Desktop.ViewModels;

namespace DtsMonitor.Agent.Desktop;

/// <summary>
/// Point d'entrée de « DTS Monitor — Agent ». Une seule interface par session : une seconde ouverture affiche la
/// fenêtre existante. Arguments : <c>--tray</c> (démarrage réduit), <c>--page enrollment</c>, <c>--dev-console</c>
/// (service lancé en console : vérification du service propriétaire du canal désactivée).
/// </summary>
internal sealed partial class App : IDisposable
{
    private const string InstanceName = "DtsMonitor.Agent.Desktop";

    private Mutex? _instance;
    private EventWaitHandle? _showSignal;
    private TrayIcon? _tray;
    private MainWindow? _window;
    private MainViewModel? _viewModel;
    private DispatcherTimer? _timer;

    public void Dispose()
    {
        _timer?.Stop();
        _tray?.Dispose();
        _showSignal?.Dispose();
        _instance?.Dispose();
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var arguments = e.Args;
        _instance = new Mutex(false, @"Local\" + InstanceName);
        var relaunched = arguments.Contains("--page");
        if (!_instance.WaitOne(relaunched ? TimeSpan.FromSeconds(10) : TimeSpan.Zero))
        {
            using var signal = EventWaitHandle.OpenExisting(@"Local\" + InstanceName + ".Show");
            signal.Set();
            Shutdown();
            return;
        }

        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\" + InstanceName + ".Show");
        var expectedService = arguments.Contains("--dev-console") ? null : PipeAgentConnection.ServiceName;
        _viewModel = new MainViewModel(new PipeAgentConnection(expectedService), new WindowsElevation(), TimeProvider.System);
        _viewModel.Enrollment.Relaunched += (_, _) => Quit();
        _window = new MainWindow { DataContext = _viewModel };
        _tray = new TrayIcon(ShowWindow, () => _ = RefreshAsync(), Quit);

        var page = Array.IndexOf(arguments, "--page") is var index and >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : "home";
        _viewModel.NavigateCommand.Execute(page);
        if (!arguments.Contains("--tray"))
        {
            ShowWindow();
        }

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _timer.Tick += async (_, _) =>
        {
            if (_window.IsVisible || DateTime.UtcNow.Second < 5)
            {
                await RefreshAsync();
            }
        };
        _timer.Start();
        _ = Task.Run(WaitForShowRequests);
        await RefreshAsync();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Dispose();
        base.OnExit(e);
    }

    private async Task RefreshAsync()
    {
        if (_viewModel is null)
        {
            return;
        }

        await _viewModel.RefreshAsync();
        _tray?.SetText(_viewModel.TrayText);
    }

    private void ShowWindow()
    {
        if (_window is null)
        {
            return;
        }

        _window.Show();
        if (_window.WindowState == WindowState.Minimized)
        {
            _window.WindowState = WindowState.Normal;
        }

        _window.Activate();
        _ = RefreshAsync();
    }

    private void WaitForShowRequests()
    {
        while (_showSignal is { } signal)
        {
            try
            {
                signal.WaitOne();
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            Dispatcher.Invoke(ShowWindow);
        }
    }

    private void Quit()
    {
        if (_window is not null)
        {
            _window.AllowClose = true;
            _window.Close();
        }

        _instance?.ReleaseMutex();
        Shutdown();
    }
}
