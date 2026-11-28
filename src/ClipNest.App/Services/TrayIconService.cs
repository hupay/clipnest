using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace ClipNest.App.Services;

/// <summary>托盘图标与右键菜单：显示主窗口 / 暂停监听 / 开机启动 / 退出。</summary>
public sealed class TrayIconService : IDisposable
{
    private readonly WinForms.NotifyIcon _notifyIcon;
    private readonly WinForms.ContextMenuStrip _menu;
    private readonly WinForms.ToolStripMenuItem _pauseItem;
    private readonly WinForms.ToolStripMenuItem _autoStartItem;
    private readonly Drawing.Icon _icon;
    private bool _disposed;

    public TrayIconService(
        Action show,
        Action settings,
        Action capture,
        Action exit,
        Action togglePause,
        Action toggleAutoStart,
        bool autoStartEnabled)
    {
        _menu = new WinForms.ContextMenuStrip();

        var showItem = new WinForms.ToolStripMenuItem("显示主窗口", null, (_, _) => show())
        {
            Font = new Drawing.Font("Microsoft YaHei UI", 9F, Drawing.FontStyle.Bold)
        };
        var settingsItem = new WinForms.ToolStripMenuItem("设置…", null, (_, _) => settings());
        var captureItem = new WinForms.ToolStripMenuItem("保存当前剪贴板", null, (_, _) => capture())
        {
            ShortcutKeyDisplayString = "Ctrl+Alt+C"
        };
        _pauseItem = new WinForms.ToolStripMenuItem("暂停监听", null, (_, _) => togglePause());
        _autoStartItem = new WinForms.ToolStripMenuItem("开机启动", null, (_, _) => toggleAutoStart())
        {
            Checked = autoStartEnabled,
            CheckOnClick = false
        };
        var exitItem = new WinForms.ToolStripMenuItem("退出", null, (_, _) => exit());

        _menu.Items.Add(showItem);
        _menu.Items.Add(settingsItem);
        _menu.Items.Add(captureItem);
        _menu.Items.Add(new WinForms.ToolStripSeparator());
        _menu.Items.Add(_pauseItem);
        _menu.Items.Add(_autoStartItem);
        _menu.Items.Add(new WinForms.ToolStripSeparator());
        _menu.Items.Add(exitItem);

        _icon = LoadIcon();
        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = _icon,
            Text = "随手存 · 监听中",
            Visible = true,
            ContextMenuStrip = _menu
        };
        _notifyIcon.DoubleClick += (_, _) => show();
        _notifyIcon.BalloonTipTitle = "随手存";
        _notifyIcon.BalloonTipText = "正在后台监听剪贴板。按 Ctrl+Alt+Space 打开快速面板。";
        _notifyIcon.ShowBalloonTip(2500);
    }

    public void SetPaused(bool paused)
    {
        _pauseItem.Text = paused ? "恢复监听" : "暂停监听";
        _notifyIcon.Text = paused ? "随手存 · 已暂停" : "随手存 · 监听中";
    }

    public void SetAutoStart(bool enabled) => _autoStartItem.Checked = enabled;

    public void ShowMessage(string message)
    {
        _notifyIcon.BalloonTipText = message;
        _notifyIcon.ShowBalloonTip(2000);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _icon.Dispose();
    }

    private static Drawing.Icon LoadIcon()
    {
        try
        {
            var processPath = AppExecutable.Resolve();
            if (!string.IsNullOrWhiteSpace(processPath))
            {
                var extracted = Drawing.Icon.ExtractAssociatedIcon(processPath);
                if (extracted is not null)
                {
                    using (extracted)
                    {
                        return (Drawing.Icon)extracted.Clone();
                    }
                }
            }
        }
        catch
        {
            // 回退到系统图标
        }

        return (Drawing.Icon)Drawing.SystemIcons.Application.Clone();
    }
}
