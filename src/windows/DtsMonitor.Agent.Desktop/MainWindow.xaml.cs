using System.ComponentModel;

namespace DtsMonitor.Agent.Desktop;

/// <summary>Fenêtre principale ; la fermer la masque dans la zone de notification sans arrêter la collecte.</summary>
internal sealed partial class MainWindow
{
    public MainWindow()
    {
        InitializeComponent();
    }

    /// <summary>Autorise la fermeture réelle (commande « Quitter »).</summary>
    public bool AllowClose { get; set; }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;
            Hide();
        }

        base.OnClosing(e);
    }
}
