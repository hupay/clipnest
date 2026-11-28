namespace ClipNest.Core.Models;

/// <summary>规范化后的入库单元，哈希已计算，可直接查重。</summary>
public sealed record NormalizedClip
{
    public ClipType Type { get; init; }
    public string ContentHash { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string? TextContent { get; init; }
    public string? MetaJson { get; init; }
    public string? SizeLabel { get; init; }
    public byte[]? ImagePng { get; init; }
    public byte[]? Thumbnail { get; init; }
    public int? ImageWidth { get; init; }
    public int? ImageHeight { get; init; }
    public string? SourceApp { get; init; }
    public string? SourceTitle { get; init; }
    public DateTimeOffset CapturedAt { get; init; } = DateTimeOffset.UtcNow;
}
