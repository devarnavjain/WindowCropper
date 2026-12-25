using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using WindowCropper.Native;

namespace WindowCropper.Services;

/// <summary>
/// Manages the system tray icon and context menu.
/// </summary>
public sealed class TrayService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly Icon _trayIcon;
    private readonly ToolStripMenuItem _cropItem;
    private readonly ToolStripMenuItem _restoreItem;

    public event Action? SettingsRequested;
    public event Action? CropRequested;
    public event Action? RestoreAllRequested;
    public event Action? ExitRequested;

    public TrayService()
    {
        _trayIcon = LoadAppIcon() ?? CreateCropIcon();

        var menu = new ContextMenuStrip();
        menu.Items.Add("Open Settings", null, (_, _) => SettingsRequested?.Invoke());
        menu.Items.Add(new ToolStripSeparator());
        _cropItem = new ToolStripMenuItem("Crop Window (Ctrl + Shift + X)", null, (_, _) => CropRequested?.Invoke());
        _restoreItem = new ToolStripMenuItem("Restore All Windows (Ctrl + Shift + R)", null, (_, _) => RestoreAllRequested?.Invoke());
        menu.Items.Add(_cropItem);
        menu.Items.Add(_restoreItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit (Restores All)", null, (_, _) => ExitRequested?.Invoke());

        _notifyIcon = new NotifyIcon
        {
            Icon = _trayIcon,
            Text = "WindowCropper",
            ContextMenuStrip = menu,
            Visible = true
        };

        _notifyIcon.DoubleClick += (_, _) => SettingsRequested?.Invoke();
    }

    public void UpdateShortcutLabels(string cropShortcut, string restoreShortcut)
    {
        _cropItem.Text = $"Crop Window ({cropShortcut})";
        _restoreItem.Text = $"Restore All Windows ({restoreShortcut})";
        string tooltip = $"WindowCropper ({cropShortcut})";
        _notifyIcon.Text = tooltip.Length > 63 ? tooltip[..63] : tooltip;
    }

    public void ShowBalloon(string title, string message, ToolTipIcon icon = ToolTipIcon.Info)
    {
        _notifyIcon.ShowBalloonTip(3500, title, message, icon);
    }

    private static Icon? LoadAppIcon()
    {
        try
        {
            var streamInfo = System.Windows.Application.GetResourceStream(
                new Uri("pack://application:,,,/Assets/WindowCropper.ico"));
            if (streamInfo?.Stream is not null)
            {
                using var stream = streamInfo.Stream;
                return new Icon(stream, new Size(32, 32));
            }
        }
        catch
        {
            // Fall back to procedurally drawn icon
        }

        return null;
    }

    private static Icon CreateCropIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.FromArgb(15, 23, 42));

            using var pen = new Pen(Color.FromArgb(56, 189, 248), 3f);
            g.DrawRectangle(pen, 6, 6, 16, 16);

            using var accent = new Pen(Color.FromArgb(248, 250, 252), 2.5f);
            g.DrawLine(accent, 10, 26, 26, 26);
            g.DrawLine(accent, 26, 10, 26, 26);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            return (Icon)Icon.FromHandle(hIcon).Clone();
        }
        finally
        {
            NativeMethods.DeleteObject(hIcon);
        }
    }

    public void Dispose()
    {
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _trayIcon.Dispose();
    }
}
