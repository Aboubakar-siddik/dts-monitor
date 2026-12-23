using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Extensions.Time.Testing;
using PcSentinel.Agent.Desktop.ViewModels;
using PcSentinel.Agent.Desktop.Views;
using PcSentinel.Windows.LocalChannel;

namespace PcSentinel.Agent.Desktop.Tests;

/// <summary>
/// Rendu réel des écrans en images (artifacts/ui) pour la vérification visuelle ; échoue si une vue ne se charge pas
/// ou si une liaison de données est rompue.
/// </summary>
[Trait("Category", "Windows")]
public sealed class VisualRenderingTests
{
    [Fact]
    public void Les_ecrans_principaux_se_rendent_sans_erreur_de_liaison()
    {
        var output = Path.Combine(FindRoot(), "artifacts", "ui");
        Directory.CreateDirectory(output);
        var bindingErrors = new List<string>();

        RunSta(() =>
        {
            if (Application.Current is null)
            {
                // Application neutre avec le thème de l'agent : App.OnStartup (instance unique, canal local) ne doit pas
                // s'exécuter pendant le rendu, sinon l'interface déjà ouverte sur le poste provoque l'arrêt de l'application.
                var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                application.Resources.MergedDictionaries.Add(
                    new ResourceDictionary { Source = new Uri("/PcSentinel.Agent.Desktop;component/Themes/Theme.xaml", UriKind.Relative) });
            }

            PresentationTraceSources.Refresh();
            PresentationTraceSources.DataBindingSource.Listeners.Add(new CollectingListener(bindingErrors));
            PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;

            Render(output, "1-service-arrete", main => main.Home, connection => connection.Failure = new LocalChannelException("Le service PC Sentinel Agent ne répond pas (arrêté ou non installé)."));
            Render(output, "2-accueil-non-enrole", main => main.Home, connection => connection.Status = Samples.NotEnrolled(Samples.StandardUser));
            Render(output, "3-accueil-supervise", main => main.Home, connection => connection.Status = Samples.Active(Samples.StandardUser));
            Render(output, "4-enrolement-utilisateur-standard", main => main.Enrollment, connection => connection.Status = Samples.NotEnrolled(Samples.StandardUser));
            Render(output, "5-enrolement-administrateur", main => main.Enrollment, connection => connection.Status = Samples.NotEnrolled(Samples.Administrator), verify: true);
            Render(output, "6-diagnostic", main => main.Diagnostic, connection => connection.Status = Samples.Active(Samples.StandardUser));
            Render(output, "7-performances", main => main.Performance, connection =>
            {
                connection.Status = Samples.Active(Samples.StandardUser);
                connection.Measurements = Samples.Measurements();
            });
            Render(output, "8-parametres", main => main.Settings, connection => connection.Status = Samples.Active(Samples.StandardUser));
        });

        Assert.Empty(bindingErrors);
        Assert.Equal(8, Directory.GetFiles(output, "*.png").Count(file => !Path.GetFileName(file).StartsWith("serveur-", StringComparison.Ordinal)));
    }

    private static void Render(string output, string name, Func<MainViewModel, object> page, Action<FakeConnection> setup, bool verify = false)
    {
        var connection = new FakeConnection();
        setup(connection);
        var main = new MainViewModel(connection, new FakeElevation(true), new FakeTimeProvider(Samples.Now));
        main.CurrentPage = page(main);
        main.RefreshAsync().GetAwaiter().GetResult();
        if (verify)
        {
            main.Enrollment.Address = "192.168.1.10:8443";
            main.Enrollment.Fingerprint = "A1:B2:C3:D4:E5:F6:07:18:29:3A:4B:5C:6D:7E:8F:90:A1:B2:C3:D4:E5:F6:07:18:29:3A:4B:5C:6D:7E:8F:90";
            main.Enrollment.CheckServerCommand.ExecuteAsync(null).GetAwaiter().GetResult();
        }

        main.CurrentPage = page(main);
        var shell = new ShellView { DataContext = main, Width = 1000, Height = 680 };
        shell.Measure(new Size(1000, 680));
        shell.Arrange(new Rect(0, 0, 1000, 680));
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
        shell.UpdateLayout();

        var bitmap = new RenderTargetBitmap(1000, 680, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(shell);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(output, name + ".png"));
        encoder.Save(file);
    }

    private static void RunSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            ExceptionDispatchInfo.Throw(failure);
        }
    }

    private static string FindRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "global.json")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("Racine du dépôt introuvable.");
    }

    private sealed class CollectingListener(List<string> errors) : TraceListener
    {
        public override void Write(string? message)
        {
        }

        public override void WriteLine(string? message)
        {
            if (message is not null)
            {
                errors.Add(message);
            }
        }
    }
}
