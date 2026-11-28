namespace ClipNest.Core.Models;

/// <summary>从剪贴板读出、尚未规范化的原始内容。</summary>
public sealed class RawClip
{
    public string? Text { get; init; }
    public string? Html { get; init; }
    public byte[]? PngBytes { get; init; }
    public byte[]? Thumbnail { get; init; }
    public int? ImageWidth { get; init; }
    public int? ImageHeight { get; init; }
    public IReadOnlyList<ClipFileRef>? Files { get; init; }
    public long? VideoDurationMs { get; init; }
    public string? SourceApp { get; init; }
    public string? SourceTitle { get; init; }
    public DateTimeOffset CapturedAt { get; init; } = DateTimeOffset.UtcNow;
}
