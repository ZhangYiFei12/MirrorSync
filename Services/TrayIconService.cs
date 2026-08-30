using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace MirrorSync.Services;

/// <summary>系统托盘图标服务（基于 WinForms NotifyIcon，在 WPF UI 线程上创建）。</summary>
public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _toggleWatchItem;

    public event Action? ShowRequested;
    public event Action? SyncNowRequested;
    public event Action? ToggleWatchRequested;
    public event Action? ExitRequested;

    public TrayIconService()
    {
        Icon trayIcon;
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
        if (File.Exists(iconPath))
            trayIcon = new Icon(iconPath);
        else
            trayIcon = SystemIcons.Application;

        _icon = new NotifyIcon
        {
            Icon = trayIcon,
            Text = "MirrorSync 双向同步工具",
            Visible = true,
        };

        var menu = new ContextMenuStrip();
        var showItem = new ToolStripMenuItem("显示主界面");
        var syncItem = new ToolStripMenuItem("立即同步");
        _toggleWatchItem = new ToolStripMenuItem("暂停监控");
        var exitItem = new ToolStripMenuItem("退出");

        showItem.Click += (_, _) => ShowRequested?.Invoke();
        syncItem.Click += (_, _) => SyncNowRequested?.Invoke();
        _toggleWatchItem.Click += (_, _) => ToggleWatchRequested?.Invoke();
        exitItem.Click += (_, _) => ExitRequested?.Invoke();

        menu.Items.Add(showItem);
        menu.Items.Add(syncItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_toggleWatchItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);

        _icon.ContextMenuStrip = menu;
        _icon.DoubleClick += (_, _) => ShowRequested?.Invoke();
    }

    public void SetWatchRunning(bool running)
        => _toggleWatchItem.Text = running ? "暂停监控" : "恢复监控";

    public void ShowBalloon(string title, string text)
    {
        _icon.ShowBalloonTip(3000, title, text, ToolTipIcon.Info);
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
