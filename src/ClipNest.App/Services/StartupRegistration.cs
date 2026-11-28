using ClipNest.Core.Diagnostics;
using Microsoft.Win32;

namespace ClipNest.App.Services;

/// <summary>
/// 通过 HKCU\...\Run 注册开机启动，命令固定带 --minimized，登录时不弹主窗口。
/// </summary>
public sealed class StartupRegistration
{
    private const string DefaultKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string DefaultValueName = "ClipNest";

    private readonly string _keyPath;
    private readonly string _valueName;

    public StartupRegistration(
        string keyPath = DefaultKeyPath,
        string valueName = DefaultValueName)
    {
        _keyPath = keyPath;
        _valueName = valueName;
    }

    public bool IsEnabled
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(_keyPath, writable: false);
                return key?.GetValue(_valueName) is string value && !string.IsNullOrWhiteSpace(value);
            }
            catch (Exception exception)
            {
                AppLog.Error("读取开机启动状态失败", exception);
                return false;
            }
        }
    }

    public string? GetRegisteredCommand()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(_keyPath, writable: false);
            return key?.GetValue(_valueName) as string;
        }
        catch
        {
            return null;
        }
    }

    public bool SetEnabled(bool enabled, string? executablePath = null)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(_keyPath, writable: true);
            if (key is null) return false;

            if (enabled)
            {
                var path = executablePath ?? AppExecutable.Resolve();
                if (string.IsNullOrWhiteSpace(path)) return false;

                key.SetValue(_valueName, $"\"{path}\" --minimized", RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(_valueName, throwOnMissingValue: false);
            }

            return true;
        }
        catch (Exception exception)
        {
            AppLog.Error(enabled ? "写入开机启动失败" : "移除开机启动失败", exception);
            return false;
        }
    }
}
