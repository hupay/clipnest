using System.Windows;
using System.Windows.Interop;
using ClipNest.App.Services;
using ClipNest.Archive;
using ClipNest.Capture;
using ClipNest.Core.Diagnostics;
using ClipNest.Core.Services;
using ClipNest.Ocr;
using ClipNest.Storage;
using Application = System.Windows.Application;
using MessageBox = System.Windows.MessageBox;

namespace ClipNest.App;

public partial class App : Application
{
    private SingleInstance? _singleInstance;
    private SqliteClipRepository? _repository;
    private FileBlobStore? _blobStore;
    private OcrService? _ocrService;
    private ClipArchiveService? _archiveService;
    private CapturePipeline? _pipeline;
    private MainWindow? _mainWindow;
    private SettingsWindow? _settingsWindow;
    private QuickPanelWindow? _quickPanel;
    private TrayIconService? _trayIcon;
    private GlobalHotkey? _hotkey;
    private GlobalHotkey? _captureHotkey;
    private AppStateService? _stateService;
    private bool _isExiting;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var startMinimized = e.Args.Any(arg =>
            string.Equals(arg, "--minimized", StringComparison.OrdinalIgnoreCase));

        try
        {
            _singleInstance = new SingleInstance("ClipNest");
            if (!_singleInstance.IsFirstInstance)
            {
                // 开机启动时如果已有实例，只退出，不把窗口弹出来
                if (!startMinimized) _singleInstance.SignalShow();
                Shutdown();
                return;
            }

            _singleInstance.ShowRequested += (_, _) => Dispatcher.InvokeAsync(ShowMainWindow);

            var paths = new StoragePaths();
            paths.EnsureCreated();
            AppLog.Configure(paths.LogPath);
            AppLog.Info(startMinimized ? "启动 ClipNest（开机启动）" : "启动 ClipNest");

            ForegroundWindow.StartTracking();

            var settingsStore = new AppSettingsStore(paths);
            var settings = settingsStore.Load();
            settingsStore.Save(settings);

            var startupRegistration = new StartupRegistration();
            if (!startupRegistration.SetEnabled(settings.AutoStart))
                AppLog.Warn("开机启动注册失败，可稍后在托盘菜单重试");
            AppLog.Info(settings.AutoStart ? "开机启动已开启" : "开机启动已关闭");

            _repository = new SqliteClipRepository(paths);
            await _repository.InitializeAsync();

            _blobStore = new FileBlobStore(paths);
            _ocrService = new OcrService();
            _archiveService = new ClipArchiveService(_repository, _blobStore);
            var ingestion = new ClipIngestionService(_repository, _blobStore);

            _pipeline = new CapturePipeline(ingestion);
            _pipeline.ItemIngested += (_, result) => _mainWindow?.NotifyIngested(result);
            _pipeline.Error += (_, exception) => AppLog.Error("采集链路异常", exception);
            _pipeline.Start(settings.RealtimeCapture);
            _ = _pipeline.Ready.ContinueWith(
                task => AppLog.Warn($"剪贴板监听初始化失败：{task.Exception?.GetBaseException().Message}"),
                TaskContinuationOptions.OnlyOnFaulted);

            _stateService = new AppStateService(
                paths,
                _repository,
                _pipeline,
                settingsStore,
                startupRegistration,
                settings,
                _archiveService);

            _stateService.AutoStartChanged += (_, _) => _trayIcon?.SetAutoStart(_stateService.AutoStart);
            _stateService.PausedChanged += (_, paused) =>
            {
                _trayIcon?.SetPaused(paused);
                _mainWindow?.SetPaused(paused);
            };
            _stateService.RealtimeChanged += (_, _) =>
                _mainWindow?.SetRealtime(_stateService.RealtimeCapture);

            _mainWindow = new MainWindow(_repository, _blobStore, _ocrService, ingestion);
            _mainWindow.SettingsRequested += (_, _) => ShowSettings();
            _mainWindow.CaptureRequested += (_, _) => CaptureNow();
            _mainWindow.SetRealtime(settings.RealtimeCapture);
            MainWindow = _mainWindow;

            // 开机启动时不显示窗口，但仍需创建 HWND 注册全局热键
            new WindowInteropHelper(_mainWindow).EnsureHandle();

            _hotkey = new GlobalHotkey();
            _hotkey.Pressed += (_, _) => ShowQuickPanel();
            if (!_hotkey.Register(_mainWindow))
                AppLog.Warn("全局快捷键 Ctrl+Alt+Space 注册失败，可能被其他程序占用");

            _captureHotkey = new GlobalHotkey(0x4E54, 0x0002 | 0x0001, 0x43);
            _captureHotkey.Pressed += (_, _) => CaptureNow();
            if (!_captureHotkey.Register(_mainWindow))
                AppLog.Warn("保存快捷键 Ctrl+Alt+C 注册失败，可能被其他程序占用");

            if (!startMinimized)
                _mainWindow.Show();

            _trayIcon = new TrayIconService(
                show: () => { Dispatcher.InvokeAsync(ShowMainWindow); },
                settings: () => { Dispatcher.InvokeAsync(ShowSettings); },
                capture: () => { Dispatcher.InvokeAsync(CaptureNow); },
                exit: () => { Dispatcher.InvokeAsync(ExitApplication); },
                togglePause: () => { Dispatcher.InvokeAsync(TogglePause); },
                toggleAutoStart: () => { Dispatcher.InvokeAsync(ToggleAutoStart); },
                autoStartEnabled: _stateService.AutoStart);
        }
        catch (Exception exception)
        {
            AppLog.Error("启动失败", exception);
            MessageBox.Show(
                $"随手存启动失败：{exception.Message}\n\n日志：{AppLog.LogPath}",
                "随手存",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void ShowMainWindow()
    {
        if (_mainWindow is null) return;

        if (!_mainWindow.IsVisible) _mainWindow.Show();
        if (_mainWindow.WindowState == WindowState.Minimized)
            _mainWindow.WindowState = WindowState.Normal;

        _mainWindow.Activate();
        _mainWindow.Topmost = true;
        _mainWindow.Topmost = false;
        _mainWindow.Focus();
    }

    private void ToggleMainWindow()
    {
        if (_mainWindow is null) return;

        if (_mainWindow.IsVisible && _mainWindow.WindowState != WindowState.Minimized)
            _mainWindow.Hide();
        else
            ShowMainWindow();
    }

    private void ShowQuickPanel()
    {
        if (_stateService is null) return;

        if (_quickPanel is { IsVisible: true })
        {
            _quickPanel.Hide();
            return;
        }

        _quickPanel ??= new QuickPanelWindow(_stateService);
        AppLog.Info("打开快速面板");
        _quickPanel.ShowPanel();
    }

    private void ShowSettings()
    {
        if (_stateService is null) return;

        if (_settingsWindow is { IsVisible: true })
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(_stateService);
        _settingsWindow.DataImported += (_, _) => _mainWindow?.RefreshAfterDataChange();
        if (_mainWindow is { IsVisible: true })
        {
            _settingsWindow.Owner = _mainWindow;
            _settingsWindow.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            _settingsWindow.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
    }

    private void TogglePause()
    {
        if (_stateService is null) return;

        if (!_stateService.RealtimeCapture)
        {
            _trayIcon?.ShowMessage("当前为手动捕获，无需暂停");
            return;
        }

        var paused = _stateService.TogglePause();
        AppLog.Info(paused ? "监听已暂停" : "监听已恢复");
    }

    private void CaptureNow()
    {
        if (_pipeline is null) return;

        var captured = _pipeline.CaptureNow();
        _trayIcon?.ShowMessage(captured ? "已保存当前剪贴板" : "剪贴板没有可保存内容");
    }

    private void ToggleAutoStart()
    {
        if (_stateService is null) return;

        _stateService.SetAutoStart(!_stateService.AutoStart);
        AppLog.Info(_stateService.AutoStart ? "已开启开机启动" : "已关闭开机启动");
    }

    private async void ExitApplication()
    {
        if (_isExiting) return;
        _isExiting = true;

        try
        {
            AppLog.Info("开始退出");
            _hotkey?.Dispose();
            _captureHotkey?.Dispose();
            ForegroundWindow.StopTracking();
            _trayIcon?.Dispose();
            _settingsWindow?.Close();
            _quickPanel?.Close();

            if (_pipeline is not null)
                await _pipeline.DisposeAsync();

            _mainWindow?.CloseForExit();
            _ocrService?.Dispose();
        }
        catch (Exception exception)
        {
            AppLog.Error("退出清理失败", exception);
        }
        finally
        {
            _singleInstance?.Dispose();
            Shutdown();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
