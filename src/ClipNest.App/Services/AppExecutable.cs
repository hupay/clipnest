using System.IO;
using Path = System.IO.Path;

namespace ClipNest.App.Services;

/// <summary>
/// 解析真正的应用可执行文件。通过 dotnet run 启动时 ProcessPath 可能是 dotnet.exe，
/// 此时回退到应用目录里的 apphost（ClipNest.exe）。
/// </summary>
public static class AppExecutable
{
    public static string? Resolve()
    {
        var processPath = Environment.ProcessPath;

        if (!string.IsNullOrWhiteSpace(processPath) &&
            !string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            return processPath;
        }

        var appHost = Path.Combine(AppContext.BaseDirectory, "ClipNest.exe");
        return File.Exists(appHost) ? appHost : processPath;
    }
}
