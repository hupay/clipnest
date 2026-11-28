namespace ClipNest.Core.Services;

public static class ProjectName
{
    public const int MaxLength = 32;

    public static string? Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;

        var value = raw.Trim();
        return value.Length <= MaxLength ? value : value[..MaxLength];
    }
}
