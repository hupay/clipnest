using System.IO;
using System.Text.Json;
using ClipNest.Core.Diagnostics;
using ClipNest.Storage;
using Path = System.IO.Path;

namespace ClipNest.App.Services;

public sealed class AppSettings
{
    /// <summary>默认开启开机启动。</summary>
    public bool AutoStart { get; set; } = true;

    /// <summary>默认关闭后台监听，仅在手动捕获时入库。</summary>
    public bool RealtimeCapture { get; set; }
}

public sealed class AppSettingsStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };
    private readonly string _path;

    public AppSettingsStore(StoragePaths paths)
    {
        _path = Path.Combine(paths.Root, "config.json");
    }

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(_path)) return new AppSettings();
            var json = File.ReadAllText(_path);
            return JsonSerializer.Deserialize<AppSettings>(json, Options) ?? new AppSettings();
        }
        catch (Exception exception)
        {
            AppLog.Warn($"读取设置失败，使用默认值：{exception.Message}");
            return new AppSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        try
        {
            var directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            File.WriteAllText(_path, JsonSerializer.Serialize(settings, Options));
        }
        catch (Exception exception)
        {
            AppLog.Error("保存设置失败", exception);
        }
    }
}
