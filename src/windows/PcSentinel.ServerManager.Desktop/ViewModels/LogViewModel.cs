using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PcSentinel.ServerManager.Desktop.Services;

namespace PcSentinel.ServerManager.Desktop.ViewModels;

/// <summary>Écran « Journal » : 300 dernières lignes du journal du jour.</summary>
internal sealed partial class LogViewModel(ILogReader reader) : ObservableObject
{
    [ObservableProperty]
    public partial string Text { get; set; } = string.Empty;

    public string Directory => reader.Directory;

    [RelayCommand]
    public void Refresh()
    {
        try
        {
            var lines = reader.ReadTail(300);
            Text = lines.Count == 0 ? "Journal vide : le service n'a pas encore démarré." : string.Join(Environment.NewLine, lines);
        }
        catch (IOException failure)
        {
            Text = $"Journal illisible : {failure.Message}";
        }
        catch (UnauthorizedAccessException)
        {
            Text = "Accès au journal refusé : ouvrez le gestionnaire en administrateur.";
        }
    }

    [RelayCommand]
    private void OpenFolder()
    {
        if (System.IO.Directory.Exists(reader.Directory))
        {
            System.Diagnostics.Process.Start("explorer.exe", reader.Directory);
        }
    }
}
