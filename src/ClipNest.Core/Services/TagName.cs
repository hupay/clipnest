namespace ClipNest.Core.Services;

public static class TagName
{
    public const int MaxLength = 24;

    public static string? Normalize(string? raw)
    {
        var value = raw?.Trim();
        if (string.IsNullOrWhiteSpace(value)) return null;

        value = value.TrimStart('#').Trim();
        if (value.Length == 0) return null;

        value = string.Join('-', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        return value.Length <= MaxLength ? value : value[..MaxLength];
    }
}
