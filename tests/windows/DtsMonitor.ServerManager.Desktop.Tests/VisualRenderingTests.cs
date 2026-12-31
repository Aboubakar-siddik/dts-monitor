using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Extensions.Time.Testing;
using DtsMonitor.Server.Common;
using DtsMonitor.ServerManager.Desktop.Services;
using DtsMonitor.ServerManager.Desktop.ViewModels;
using DtsMonitor.ServerManager.Desktop.Views;

namespace DtsMonitor.ServerManager.Desktop.Tests;

/// <summary>Rendu réel des écrans en images (artifacts/ui/serveur-*.png) ; échoue sur une vue ou une liaison rompue.</summary>
[Trait("Category", "Windows")]
public sealed class VisualRenderingTests
{
    [Fact]
    public void Les_ecrans_du_gestionnaire_se_rendent_sans_erreur_de_liaison()
    {
        var output = Path.Combine(FindRoot(), "artifacts", "ui");
        Directory.CreateDirectory(output);
        var data = Path.Combine(Path.GetTempPath(), "dts-manager-tests", Guid.NewGuid().ToString("N"));
        var bindingErrors = new List<string>();
        try
        {
            RunSta(() =>
            {
                if (Application.Current is null)
                {
                    // Application neutre avec le thème du gestionnaire (App.OnStartup ne doit pas s'exécuter).
                    var application = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    application.Resources.MergedDictionaries.Add(
                        new ResourceDictionary { Source = new Uri("/DtsMonitor.ServerManager.Desktop;component/Themes/Theme.xaml", UriKind.Relative) });
                }

                PresentationTraceSources.Refresh();
                PresentationTraceSources.DataBindingSource.Listeners.Add(new CollectingListener(bindingErrors));
                PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;

                var service = new FakeService { State = ServiceState.Running };
                var admin = new FakeAdmin();
                var main = new MainViewModel(service, admin, new FakeProvisioner(), new FakeLogReader(), new FakeClipboard(), new EdgePaths(data), new FakeTimeProvider(Samples.Now));

                main.Setup.AdminPassword = "x";
                main.Setup.ConfigureCommand.ExecuteAsync(null).GetAwaiter().GetResult();
                Render(output, "serveur-1-configuration", main, main.Setup);

                main.Status.RefreshAsync().GetAwaiter().GetResult();
                Render(output, "serveur-2-etat", main, main.Status);

                main.Enroll.CreateCodeCommand.ExecuteAsync(null).GetAwaiter().GetResult();
                Render(output, "serveur-3-enrolement", main, main.Enroll);

                main.Devices.RefreshAsync().GetAwaiter().GetResult();
                main.Devices.LoadDetailAsync("i-1").GetAwaiter().GetResult();
                Render(output, "serveur-4-postes", main, main.Devices);

                main.Log.Refresh();
                Render(output, "serveur-5-journal", main, main.Log);

                main.Alerts.RefreshAsync().GetAwaiter().GetResult();
                Render(output, "serveur-6-alertes", main, main.Alerts);

                main.Rules.RefreshAsync().GetAwaiter().GetResult();
                Render(output, "serveur-7-regles", main, main.Rules);

                main.Parc.RefreshAsync().GetAwaiter().GetResult();
                main.Parc.Selected = main.Parc.Rows[2];
                Render(output, "serveur-8-parc", main, main.Parc);

                main.Refusals.RefreshAsync().GetAwaiter().GetResult();
                Render(output, "serveur-9-agents-inconnus", main, main.Refusals);
            });
        }
        finally
        {
            if (Directory.Exists(data))
            {
                Directory.Delete(data, recursive: true);
            }
        }

        Assert.Empty(bindingErrors);
        Assert.Equal(9, Directory.GetFiles(output, "serveur-*.png").Length);
    }

    [Fact]
    public void La_planche_d_etiquettes_se_compose_en_pages_A4_a_partir_de_la_case_choisie()
    {
        var output = Path.Combine(FindRoot(), "artifacts", "ui");
        Directory.CreateDirectory(output);
        RunSta(() =>
        {
            var labels = Enumerable.Range(1, 25)
                .Select(index => new LabelItem($"DTSM-7K3QX9W2P14M{index:0000}", $"a-{index}", Samples.Now, $"GAR-PC-{index:0000}", index == 1 ? "PC-COMPTA-01 nom très long pour vérifier la coupure" : $"PC-{index:00}", "DTS SARL"))
                .ToList();

            var sheet = Printing.LabelDocument.Build(labels, Printing.LabelLayout.SheetA4x21, firstSlot: 20);
            Assert.Equal(3, sheet.Pages.Count);
            Assert.Equal(Printing.LabelDocument.Mm(210), sheet.DocumentPaginator.PageSize.Width, 3);
            Assert.Equal(2, sheet.Pages[0].Child.Children.Count);
            Assert.Equal(21, sheet.Pages[1].Child.Children.Count);
            Assert.Equal(2, sheet.Pages[2].Child.Children.Count);
            SavePage(sheet.Pages[1].Child, Path.Combine(output, "etiquettes-planche-a4.png"));

            var single = Printing.LabelDocument.Build(labels.Take(2).ToList(), Printing.LabelLayout.SinglePerPage);
            Assert.Equal(2, single.Pages.Count);
            Assert.Equal(Printing.LabelDocument.Mm(63.5), single.DocumentPaginator.PageSize.Width, 3);
            SavePage(single.Pages[0].Child, Path.Combine(output, "etiquette-unitaire.png"));
            Assert.Throws<ArgumentOutOfRangeException>(() => Printing.LabelDocument.Build(labels, Printing.LabelLayout.SheetA4x21, firstSlot: 22));
        });
    }

    /// <summary>Rendu d'une page d'étiquettes à 200 ppp (contrôle visuel des marges et de la netteté du QR).</summary>
    private static void SavePage(FixedPage page, string path)
    {
        var size = new Size(page.Width, page.Height);
        page.Measure(size);
        page.Arrange(new Rect(size));
        page.UpdateLayout();
        var scale = 200.0 / 96.0;
        var bitmap = new RenderTargetBitmap((int)(size.Width * scale), (int)(size.Height * scale), 200, 200, PixelFormats.Pbgra32);
        bitmap.Render(page);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    private static void Render(string output, string name, MainViewModel main, object page)
    {
        main.CurrentPage = page;
        var shell = new ShellView { DataContext = main, Width = 1100, Height = 740 };
        shell.Measure(new Size(1100, 740));
        shell.Arrange(new Rect(0, 0, 1100, 740));
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(() => { }));
        shell.UpdateLayout();

        var bitmap = new RenderTargetBitmap(1100, 740, 96, 96, PixelFormats.Pbgra32);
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

    internal static string FindRoot()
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
