using System.Windows.Media.Imaging;

namespace ClipNest.Capture;

/// <summary>在剪贴板 STA 线程上读到的原始快照。图片已 Freeze，可跨线程编码。</summary>
public sealed class ClipboardSnapshot
{
    public string? Text { get; init; }
    public string? Html { get; init; }
    public BitmapSource? Image { get; init; }
    public IReadOnlyList<string>? FilePaths { get; init; }
    public string? SourceApp { get; init; }
    public string? SourceTitle { get; init; }
    public DateTimeOffset CapturedAt { get; init; } = DateTimeOffset.UtcNow;

    public bool HasContent =>
        !string.IsNullOrWhiteSpace(Text) ||
        Image is not null ||
        (FilePaths?.Count ?? 0) > 0;
}
