using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using ClipNest.App.Services;
using ClipNest.Core.Diagnostics;
using ClipNest.Core.Models;
using Path = System.IO.Path;

namespace ClipNest.App;

public partial class SettingsWindow : Window
{
    private readonly AppStateService _state;
    private bool _syncing;

    public event EventHandler? DataImported;

    public SettingsWindow(AppStateService state)
    {
        InitializeComponent();

        _state = state;
        AppIcon.Apply(this);

        Loaded += async (_, _) => await RefreshAsync();
        _state.AutoStartChanged += OnAutoStartChanged;
        _state.PausedChanged += OnPausedChanged;
        _state.RealtimeChanged += OnRealtimeChanged;
        Closed += (_, _) =>
        {
            _state.AutoStartChanged -= OnAutoStartChanged;
            _state.PausedChanged -= OnPausedChanged;
            _state.RealtimeChanged -= OnRealtimeChanged;
        };
    }

    private async Task RefreshAsync()
    {
        _syncing = true;
        try
        {
            VersionText.Text = "v" + (Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "0.1.0");
            DataPathText.Text = _state.Paths.Root;
            DatabasePathText.Text = _state.Paths.DatabasePath;
            LogPathText.Text = _state.Paths.LogPath;
            AutoStartToggle.IsChecked = _state.AutoStart;
            RealtimeToggle.IsChecked = _state.RealtimeCapture;
            PauseToggle.IsChecked = _state.IsPaused;
            PauseToggle.IsEnabled = _state.RealtimeCapture;
            UpdateListeningState();

            var stats = await _state.Repository.GetStatsAsync();
            ItemCountText.Text = stats.ItemCount.ToString("N0");
            DuplicateHitsText.Text = stats.DuplicateHits.ToString("N0");
            DatabaseSizeText.Text = ByteSize.Format(stats.DatabaseBytes);
        }
        catch (Exception exception)
        {
            AppLog.Error("刷新设置信息失败", exception);
            StatusText.Text = "读取信息失败，请查看日志";
        }
        finally
        {
            _syncing = false;
        }
    }

    private void UpdateListeningState()
    {
        var active = _state.RealtimeCapture && !_state.IsPaused;
        ListeningStateText.Text = !_state.RealtimeCapture
            ? "手动捕获"
            : _state.IsPaused ? "已暂停" : "监听中";
        ListeningStateText.Foreground = (System.Windows.Media.Brush)FindResource(
            active ? "AccentDarkBrush" : "MutedBrush");
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void AutoStartToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;

        _state.SetAutoStart(AutoStartToggle.IsChecked == true);
        StatusText.Text = _state.AutoStart ? "已开启开机启动" : "已关闭开机启动";
    }

    private void PauseToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;

        _state.SetPaused(PauseToggle.IsChecked == true);
        UpdateListeningState();
        StatusText.Text = _state.IsPaused ? "已暂停监听" : "已恢复监听";
    }

    private void RealtimeToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;

        _state.SetRealtimeCapture(RealtimeToggle.IsChecked == true);
        PauseToggle.IsEnabled = _state.RealtimeCapture;
        UpdateListeningState();
        StatusText.Text = _state.RealtimeCapture ? "已开启实时监听" : "已切换为手动捕获";
    }

    private void OnRealtimeChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.InvokeAsync(() => OnRealtimeChanged(sender, e));
            return;
        }

        _syncing = true;
        RealtimeToggle.IsChecked = _state.RealtimeCapture;
        PauseToggle.IsEnabled = _state.RealtimeCapture;
        _syncing = false;
        UpdateListeningState();
    }

    private void OnAutoStartChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.InvokeAsync(() => OnAutoStartChanged(sender, e));
            return;
        }

        _syncing = true;
        AutoStartToggle.IsChecked = _state.AutoStart;
        _syncing = false;
    }

    private void OnPausedChanged(object? sender, bool paused)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.InvokeAsync(() => OnPausedChanged(sender, paused));
            return;
        }

        _syncing = true;
        PauseToggle.IsChecked = paused;
        _syncing = false;
        UpdateListeningState();
    }

    private void OpenDataDirectory_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_state.Paths.Root);
            Process.Start(new ProcessStartInfo(_state.Paths.Root) { UseShellExecute = true });
            StatusText.Text = "已打开数据目录";
        }
        catch (Exception exception)
        {
            AppLog.Error("打开数据目录失败", exception);
            StatusText.Text = "打开目录失败";
        }
    }

    private void CopyPath_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            System.Windows.Clipboard.SetText(_state.Paths.Root);
            StatusText.Text = "数据目录已复制";
        }
        catch (Exception exception)
        {
            AppLog.Error("复制数据目录失败", exception);
            StatusText.Text = "复制失败";
        }
    }

    private void OpenLogs_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var logPath = _state.Paths.LogPath;
            if (File.Exists(logPath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{logPath}\"")
                {
                    UseShellExecute = true
                });
            }
            else
            {
                var directory = Path.GetDirectoryName(logPath);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                Process.Start(new ProcessStartInfo(directory ?? _state.Paths.Root) { UseShellExecute = true });
            }

            StatusText.Text = "已打开日志位置";
        }
        catch (Exception exception)
        {
            AppLog.Error("打开日志失败", exception);
            StatusText.Text = "打开日志失败";
        }
    }

    private async void ExportArchive_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "导出 ClipNest 数据包",
            Filter = "ClipNest 数据包 (*.zip)|*.zip",
            FileName = $"ClipNest-{DateTime.Now:yyyyMMdd-HHmm}.zip",
            DefaultExt = ".zip",
            AddExtension = true
        };

        if (dialog.ShowDialog(this) != true) return;

        ExportArchiveButton.IsEnabled = false;
        ImportArchiveButton.IsEnabled = false;
        ArchiveStatus.Text = "导出中…";

        try
        {
            var result = await _state.Archive.ExportAsync(dialog.FileName);
            ArchiveStatus.Text = $"已导出 {result.ItemCount:N0} 条 · {result.BlobCount:N0} 个文件 · {ByteSize.Format(result.ArchiveBytes)}";
        }
        catch (Exception exception)
        {
            AppLog.Error("导出数据包失败", exception);
            ArchiveStatus.Text = "导出失败，请查看日志";
        }
        finally
        {
            ExportArchiveButton.IsEnabled = true;
            ImportArchiveButton.IsEnabled = true;
        }
    }

    private async void ImportArchive_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "导入 ClipNest 数据包",
            Filter = "ClipNest 数据包 (*.zip)|*.zip",
            CheckFileExists = true,
            Multiselect = false
        };

        if (dialog.ShowDialog(this) != true) return;

        ExportArchiveButton.IsEnabled = false;
        ImportArchiveButton.IsEnabled = false;
        ArchiveStatus.Text = "导入中…";

        try
        {
            var result = await _state.Archive.ImportAsync(dialog.FileName);
            ArchiveStatus.Text = $"导入 {result.Imported:N0} 条，跳过重复 {result.Skipped:N0} 条，失败 {result.Failed:N0} 条";
            DataImported?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception exception)
        {
            AppLog.Error("导入数据包失败", exception);
            ArchiveStatus.Text = "导入失败，请查看日志";
        }
        finally
        {
            ExportArchiveButton.IsEnabled = true;
            ImportArchiveButton.IsEnabled = true;
        }
    }
}
