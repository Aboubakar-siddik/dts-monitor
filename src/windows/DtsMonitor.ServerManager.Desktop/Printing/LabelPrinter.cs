using System.Windows;
using System.Windows.Controls;
using DtsMonitor.ServerManager.Desktop.Services;

namespace DtsMonitor.ServerManager.Desktop.Printing;

/// <summary>Impression des étiquettes QR (abstraction testable).</summary>
internal interface ILabelPrinter
{
    /// <summary>Affiche l'aperçu du document ; l'impression passe par la boîte de dialogue Windows.</summary>
    void Preview(IReadOnlyList<LabelItem> labels, LabelLayout layout, int firstSlot);
}

/// <summary>
/// Aperçu avant impression dans une fenêtre WPF (DocumentViewer) : son bouton d'impression ouvre la boîte de dialogue
/// Windows, où l'on choisit l'imprimante ou « Microsoft Print to PDF » pour obtenir un PDF. Régler l'échelle sur 100 %
/// (« taille réelle ») pour que les étiquettes tombent dans les cases de la planche.
/// </summary>
internal sealed class WpfLabelPrinter : ILabelPrinter
{
    public void Preview(IReadOnlyList<LabelItem> labels, LabelLayout layout, int firstSlot)
    {
        var document = LabelDocument.Build(labels, layout, firstSlot);
        var window = new Window
        {
            Title = $"Étiquettes QR — {labels.Count} étiquette(s) · imprimer à 100 % (taille réelle)",
            Width = 900,
            Height = 1000,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = Application.Current?.MainWindow,
            Content = new DocumentViewer { Document = document },
        };
        window.ShowDialog();
    }
}
