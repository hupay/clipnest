namespace ClipNest.Core.Diagnostics;

public static class AppLog
{
    private static readonly object Gate = new();
    private static string? _filePath;

    public static string? LogPath
    {
        get
        {
            lock (Gate) return _filePath;
        }
    }

    public static void Configure(string filePath)
    {
        lock (Gate)
        {
            _filePath = filePath;
            try
            {
                var directory = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
            }
            catch
            {
                // 日志初始化失败不应影响主流程
            }
        }
    }

    public static void Info(string message) => Write("INFO", message, null);

    public static void Warn(string message) => Write("WARN", message, null);

    public static void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    private static void Write(string level, string message, Exception? exception)
    {
        var line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}";
        if (exception is not null) line += Environment.NewLine + exception;
        System.Diagnostics.Debug.WriteLine(line);

        lock (Gate)
        {
            if (_filePath is null) return;
            try
            {
                File.AppendAllText(_filePath, line + Environment.NewLine);
            }
            catch
            {
                // 忽略日志写入失败
            }
        }
    }
}
