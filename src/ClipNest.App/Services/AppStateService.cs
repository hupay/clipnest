using ClipNest.Archive;
using ClipNest.Capture;
using ClipNest.Core.Abstractions;
using ClipNest.Storage;

namespace ClipNest.App.Services;

/// <summary>把设置、开机启动、监听暂停收在一处，主窗口 / 设置页 / 托盘共用。</summary>
public sealed class AppStateService
{
    private readonly AppSettingsStore _settingsStore;
    private readonly StartupRegistration _startupRegistration;

    public AppStateService(
        StoragePaths paths,
        IClipRepository repository,
        CapturePipeline pipeline,
        AppSettingsStore settingsStore,
        StartupRegistration startupRegistration,
        AppSettings settings,
        ClipArchiveService archive)
    {
        Paths = paths;
        Repository = repository;
        Pipeline = pipeline;
        _settingsStore = settingsStore;
        _startupRegistration = startupRegistration;
        Settings = settings;
        Archive = archive;
    }

    public StoragePaths Paths { get; }
    public IClipRepository Repository { get; }
    public CapturePipeline Pipeline { get; }
    public AppSettings Settings { get; }
    public ClipArchiveService Archive { get; }

    public bool AutoStart => Settings.AutoStart;
    public bool IsPaused => Pipeline.IsPaused;
    public bool RealtimeCapture => Settings.RealtimeCapture;

    public event EventHandler? AutoStartChanged;
    public event EventHandler<bool>? PausedChanged;
    public event EventHandler? RealtimeChanged;

    public void SetAutoStart(bool enabled)
    {
        if (Settings.AutoStart == enabled) return;

        Settings.AutoStart = enabled;
        _settingsStore.Save(Settings);
        _startupRegistration.SetEnabled(enabled);
        AutoStartChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetRealtimeCapture(bool enabled)
    {
        if (Settings.RealtimeCapture == enabled) return;

        Settings.RealtimeCapture = enabled;
        _settingsStore.Save(Settings);
        Pipeline.SetRealtime(enabled);
        RealtimeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void SetPaused(bool paused)
    {
        if (Pipeline.IsPaused == paused) return;

        Pipeline.IsPaused = paused;
        PausedChanged?.Invoke(this, paused);
    }

    public bool TogglePause()
    {
        var paused = !Pipeline.IsPaused;
        SetPaused(paused);
        return paused;
    }
}
