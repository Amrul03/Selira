using System.Windows;
using Forms = System.Windows.Forms;

namespace Widget;

/// <summary>Ikon di system tray.</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;

    public TrayIcon(Action leftClick, Action rightClick)
    {
        using var file = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/widget.ico")).Stream;
        _icon = new Forms.NotifyIcon
        {
            Text = "Widget",
            Icon = new System.Drawing.Icon(file, Forms.SystemInformation.SmallIconSize),
            Visible = true
        };
        _icon.MouseUp += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) leftClick();
            else if (e.Button == Forms.MouseButtons.Right) rightClick();
        };
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Icon?.Dispose();
        _icon.Dispose();
    }
}
