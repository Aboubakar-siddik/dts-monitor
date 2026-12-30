using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using DtsMonitor.ServerManager.Desktop.ViewModels;

namespace DtsMonitor.ServerManager.Desktop.Views;

/// <summary>Couleur associée à une gravité ; paramètre « Soft » pour le fond pâle.</summary>
internal sealed class SeverityBrushConverter : IValueConverter
{
    private static readonly Brush Good = Frozen("#1A7F37");
    private static readonly Brush Warning = Frozen("#9A6700");
    private static readonly Brush Error = Frozen("#C62828");
    private static readonly Brush Neutral = Frozen("#57606A");
    private static readonly Brush GoodSoft = Frozen("#E6F4EA");
    private static readonly Brush WarningSoft = Frozen("#FFF4D6");
    private static readonly Brush ErrorSoft = Frozen("#FDECEC");
    private static readonly Brush NeutralSoft = Frozen("#EEF1F4");

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var soft = string.Equals(parameter as string, "Soft", StringComparison.Ordinal);
        return value switch
        {
            Severity.Good => soft ? GoodSoft : Good,
            Severity.Warning => soft ? WarningSoft : Warning,
            Severity.Error => soft ? ErrorSoft : Error,
            _ => soft ? NeutralSoft : Neutral,
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();

    private static SolidColorBrush Frozen(string color)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        brush.Freeze();
        return brush;
    }
}

/// <summary>Masque un élément dont la valeur est nulle, vide, fausse ou nulle en nombre ; paramètre « Invert » pour l'inverse.</summary>
internal sealed class EmptyToCollapsedConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var empty = value is null || (value is string text && string.IsNullOrWhiteSpace(text)) || value is false || value is 0;
        if (string.Equals(parameter as string, "Invert", StringComparison.Ordinal))
        {
            empty = !empty;
        }

        return empty ? Visibility.Collapsed : Visibility.Visible;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
