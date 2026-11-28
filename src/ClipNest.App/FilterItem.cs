using Brush = System.Windows.Media.Brush;

namespace ClipNest.App;

public sealed class FilterItem
{
    public FilterItem(string id, string label, string group, int count, string glyph, Brush? dotBrush)
    {
        Id = id;
        Label = label;
        Group = group;
        Count = count;
        Glyph = glyph;
        DotBrush = dotBrush;
    }

    public string Id { get; }
    public string Label { get; }
    public string Group { get; }
    public int Count { get; }
    public string Glyph { get; }
    public Brush? DotBrush { get; }
    public bool ShowDot => DotBrush is not null;
    public string CountText => Count > 0 ? Count.ToString("N0") : string.Empty;
}
