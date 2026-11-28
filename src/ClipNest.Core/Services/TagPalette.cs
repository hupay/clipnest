namespace ClipNest.Core.Services;

public static class TagPalette
{
    private static readonly string[] Colors =
    {
        "#0F766E",
        "#3B82F6",
        "#A259FF",
        "#D97706",
        "#0EA5E9",
        "#DB2777",
        "#65A30D"
    };

    public static string ColorFor(string name)
    {
        var hash = 17;
        foreach (var ch in name)
            hash = unchecked(hash * 31 + ch);

        var index = (hash & 0x7FFFFFFF) % Colors.Length;
        return Colors[index];
    }
}
