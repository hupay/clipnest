namespace ClipNest.Core.Models;

public sealed record ClipItem
{
    public long Id { get; init; }
    public ClipType Type { get; init; }
    public string ContentHash { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string? BlobId { get; init; }
    public string? TextContent { get; init; }
    public string? SourceApp { get; init; }
    public string? SourceTitle { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset LastSeenAt { get; init; }
    public int HitCount { get; init; }
    public bool Favorite { get; init; }
    public string? MetaJson { get; init; }
    public string? SizeLabel { get; init; }
    public IReadOnlyList<string> Tags { get; init; } = Array.Empty<string>();
    public string? Project { get; init; }

    /// <summary>数据库里保存的相对路径。</summary>
    public string? BlobRelativePath { get; init; }
    public string? ThumbRelativePath { get; init; }

    /// <summary>仓储层解析出的绝对路径，供 UI 直接读取。</summary>
    public string? BlobPath { get; init; }
    public string? ThumbPath { get; init; }

    public string TypeLabel => Type.ToDisplayName();
    public string BadgeGlyph => Type.ToBadgeGlyph();
    public string SourceLabel => string.IsNullOrWhiteSpace(SourceApp) ? "未知来源" : SourceApp!;

    public string TimeLabel
    {
        get
        {
            var local = CreatedAt.ToLocalTime();
            return local.Date == DateTime.Today ? local.ToString("HH:mm") : local.ToString("MM-dd");
        }
    }

    public string HitBadge => HitCount > 0 ? $"命中 {HitCount}" : string.Empty;

    public bool HasTags => Tags.Count > 0;

    public string TagsDisplay => string.Join("  ", Tags.Select(tag => "#" + tag));

    public string Snippet
    {
        get
        {
            if (string.IsNullOrWhiteSpace(TextContent))
                return Type == ClipType.Image ? "图片预览" : string.Empty;

            var value = TextContent!.Replace('\r', ' ').Replace('\n', ' ').Trim();
            return value.Length <= 140 ? value : value[..140] + "…";
        }
    }

    public ClipMetadata? Metadata => ClipMetadata.FromJson(MetaJson);
}
