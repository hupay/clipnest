namespace ClipNest.Core.Models;

public static class VideoFile
{
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4",
        ".m4v",
        ".mov",
        ".avi",
        ".wmv",
        ".mkv",
        ".webm",
        ".flv",
        ".ts",
        ".mpg",
        ".mpeg"
    };

    public static bool IsVideoPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        return Extensions.Contains(Path.GetExtension(path));
    }
}
