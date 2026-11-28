namespace ClipNest.Core.Models;

public static class ByteSize
{
    public static string Format(long bytes)
    {
        if (bytes < 0) return "0 B";
        if (bytes < 1024) return $"{bytes} B";

        double value = bytes;
        var units = new[] { "KB", "MB", "GB", "TB" };
        var index = -1;
        do
        {
            value /= 1024;
            index++;
        } while (value >= 1024 && index < units.Length - 1);

        return $"{value:0.#} {units[index]}";
    }
}
