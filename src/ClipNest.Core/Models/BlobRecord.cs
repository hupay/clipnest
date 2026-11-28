namespace ClipNest.Core.Models;

public sealed class BlobRecord
{
    public string Id { get; init; } = string.Empty;
    public string Mime { get; init; } = "application/octet-stream";
    public string RelativePath { get; init; } = string.Empty;
    public long Bytes { get; init; }
    public int? Width { get; init; }
    public int? Height { get; init; }
    public string? ThumbRelativePath { get; init; }
}
