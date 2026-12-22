namespace PcSentinel.ServerManager.Desktop.Services;

/// <summary>Presse-papiers (remplaçable dans les tests).</summary>
internal interface IClipboard
{
    void SetText(string text);
}

/// <summary>Presse-papiers de Windows.</summary>
internal sealed class WindowsClipboard : IClipboard
{
    public void SetText(string text) => System.Windows.Clipboard.SetText(text);
}
