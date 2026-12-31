using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;
using DtsMonitor.ServerManager.Desktop.Services;
using QRCoder;

namespace DtsMonitor.ServerManager.Desktop.Printing;

/// <summary>Format d'impression des étiquettes (ADR 0016, O8).</summary>
internal enum LabelLayout
{
    /// <summary>Planche A4 de 21 étiquettes 63,5 × 38,1 mm (3 colonnes × 7 rangées, type Avery L7160).</summary>
    SheetA4x21,

    /// <summary>Une étiquette 63,5 × 38,1 mm par page (imprimante d'étiquettes).</summary>
    SinglePerPage,
}

/// <summary>Matrice QR d'une référence (modules sombres à <see langword="true"/>, zone de silence comprise).</summary>
internal static class QrMatrix
{
    /// <summary>
    /// Code la référence en QR, correction d'erreur M (15 % de modules récupérables : étiquette rayée ou salie),
    /// avec la zone de silence de 4 modules exigée par la norme.
    /// </summary>
    public static bool[,] Encode(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var rows = data.ModuleMatrix;
        var size = rows.Count;
        var matrix = new bool[size, size];
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                matrix[y, x] = rows[y][x];
            }
        }

        return matrix;
    }
}

/// <summary>
/// Document d'étiquettes QR prêt à imprimer : sous le code, numéro de parc, nom du poste et organisation en clair ;
/// le QR ne contient que la référence opaque (aucune adresse ni donnée du poste, ADR 0016 O7). Construit sur le fil
/// de l'interface (objets WPF).
/// </summary>
internal static class LabelDocument
{
    /// <summary>Planche A4 L7160 : 21 cases.</summary>
    public const int SlotsPerSheet = 21;

    private const double A4Width = 210;
    private const double A4Height = 297;
    private const double LabelWidth = 63.5;
    private const double LabelHeight = 38.1;
    private const double SheetTop = 15.15;
    private const double SheetLeft = 7.25;
    private const double ColumnPitch = 66.0;

    /// <summary>Millimètres → unités WPF (1/96 de pouce).</summary>
    public static double Mm(double millimetres) => millimetres / 25.4 * 96.0;

    /// <summary>
    /// Construit le document : sur planche, les étiquettes commencent à la case <paramref name="firstSlot"/> (1 à 21),
    /// pour réutiliser une planche entamée ; les pages suivantes repartent de la première case.
    /// </summary>
    public static FixedDocument Build(IReadOnlyList<LabelItem> labels, LabelLayout layout, int firstSlot = 1)
    {
        ArgumentNullException.ThrowIfNull(labels);
        if (firstSlot is < 1 or > SlotsPerSheet)
        {
            throw new ArgumentOutOfRangeException(nameof(firstSlot), firstSlot, "Case de départ entre 1 et 21.");
        }

        var document = new FixedDocument();
        if (layout == LabelLayout.SinglePerPage)
        {
            document.DocumentPaginator.PageSize = new Size(Mm(LabelWidth), Mm(LabelHeight));
            foreach (var label in labels)
            {
                var page = NewPage(LabelWidth, LabelHeight);
                Place(page, Label(label), 0, 0);
                Add(document, page);
            }

            return document;
        }

        document.DocumentPaginator.PageSize = new Size(Mm(A4Width), Mm(A4Height));
        FixedPage? current = null;
        var slot = firstSlot - 1;
        foreach (var label in labels)
        {
            if (current is null || slot == SlotsPerSheet)
            {
                if (current is not null)
                {
                    Add(document, current);
                    slot = 0;
                }

                current = NewPage(A4Width, A4Height);
            }

            var column = slot % 3;
            var row = slot / 3;
            Place(current, Label(label), SheetLeft + (column * ColumnPitch), SheetTop + (row * LabelHeight));
            slot++;
        }

        if (current is not null)
        {
            Add(document, current);
        }

        return document;
    }

    /// <summary>Contenu d'une étiquette 63,5 × 38,1 mm : QR à gauche, textes à droite, référence en bas.</summary>
    private static Grid Label(LabelItem label)
    {
        var grid = new Grid
        {
            Width = Mm(LabelWidth),
            Height = Mm(LabelHeight),
            Background = Brushes.White,
        };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Mm(31)) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var code = new Viewbox
        {
            Child = QrVisual(QrMatrix.Encode(label.Reference)),
            Width = Mm(29),
            Height = Mm(29),
            Margin = new Thickness(Mm(1.5), Mm(1.5), 0, 0),
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        grid.Children.Add(code);

        var text = new StackPanel { Margin = new Thickness(Mm(1), Mm(3), Mm(2), 0) };
        text.Children.Add(Line(label.AssetNumber ?? string.Empty, 11.5, FontWeights.Bold));
        text.Children.Add(Line(label.AssetName ?? string.Empty, 8.5, FontWeights.SemiBold));
        text.Children.Add(Line(label.OrganizationName ?? string.Empty, 7, FontWeights.Normal));
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var reference = Line(label.Reference, 6.5, FontWeights.Normal);
        reference.FontFamily = new FontFamily("Consolas");
        reference.Margin = new Thickness(Mm(2), 0, Mm(2), Mm(1.2));
        reference.VerticalAlignment = VerticalAlignment.Bottom;
        Grid.SetColumnSpan(reference, 2);
        grid.Children.Add(reference);
        return grid;
    }

    /// <summary>QR dessiné en vectoriel (un rectangle par module sombre) : net à toute résolution d'imprimante.</summary>
    private static System.Windows.Shapes.Path QrVisual(bool[,] matrix)
    {
        var size = matrix.GetLength(0);
        var geometry = new GeometryGroup { FillRule = FillRule.Nonzero };
        for (var y = 0; y < size; y++)
        {
            for (var x = 0; x < size; x++)
            {
                if (matrix[y, x])
                {
                    geometry.Children.Add(new RectangleGeometry(new Rect(x, y, 1.02, 1.02)));
                }
            }
        }

        geometry.Freeze();
        return new System.Windows.Shapes.Path
        {
            Data = geometry,
            Fill = Brushes.Black,
            Width = size,
            Height = size,
            Stretch = Stretch.None,
            SnapsToDevicePixels = true,
        };
    }

    private static TextBlock Line(string value, double points, FontWeight weight) => new()
    {
        Text = value,
        FontFamily = new FontFamily("Segoe UI"),
        FontSize = points * 96 / 72,
        FontWeight = weight,
        Foreground = Brushes.Black,
        TextTrimming = TextTrimming.CharacterEllipsis,
        TextWrapping = TextWrapping.NoWrap,
        Language = XmlLanguage.GetLanguage(CultureInfo.GetCultureInfo("fr-FR").IetfLanguageTag),
    };

    private static FixedPage NewPage(double widthMm, double heightMm) => new()
    {
        Width = Mm(widthMm),
        Height = Mm(heightMm),
        Background = Brushes.White,
    };

    private static void Place(FixedPage page, UIElement element, double leftMm, double topMm)
    {
        FixedPage.SetLeft(element, Mm(leftMm));
        FixedPage.SetTop(element, Mm(topMm));
        page.Children.Add(element);
    }

    private static void Add(FixedDocument document, FixedPage page)
    {
        var content = new PageContent();
        ((IAddChild)content).AddChild(page);
        document.Pages.Add(content);
    }
}
