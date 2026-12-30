using System.Windows;
using Forms = System.Windows.Forms;

namespace DtsMonitor.Agent.Desktop;

/// <summary>Icône de la zone de notification : ouvrir, actualiser, quitter l'interface (le service continue).</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;

    public TrayIcon(Action open, Action refresh, Action quit)
    {
        using var stream = System.Windows.Application.GetResourceStream(new Uri("/DtsMonitor.Agent.Desktop;component/Assets/dts-monitor.ico", UriKind.Relative))!.Stream;
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Ouvrir DTS Monitor", null, (_, _) => open());
        menu.Items.Add("Actualiser", null, (_, _) => refresh());
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Quitter l'interface (la collecte continue)", null, (_, _) => quit());
        _icon = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(stream),
            Text = "DTS Monitor",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => open();
    }

    public void SetText(string text) => _icon.Text = text.Length <= 63 ? text : text[..63];

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.ContextMenuStrip?.Dispose();
        _icon.Icon?.Dispose();
        _icon.Dispose();
    }
}
