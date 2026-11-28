namespace ClipNest.Archive;

public sealed class ArchiveManifest
{
    public int Version { get; set; } = 1;
    public DateTimeOffset ExportedAt { get; set; }
    public List<ArchiveTag> Tags { get; set; } = new();
    public List<ArchiveItem> Items { get; set; } = new();
}

public sealed class ArchiveTag
{
    public string Name { get; set; } = string.Empty;
    public string? Color { get; set; }
}

public sealed class ArchiveItem
{
    public string ContentHash { get; set; } = string.Empty;
    public string Type { get; set; } = "text";
    public string Title { get; set; } = string.Empty;
    public string? TextContent { get; set; }
    public string? SourceApp { get; set; }
    public string? SourceTitle { get; set; }
    public long CreatedAt { get; set; }
    public long LastSeenAt { get; set; }
    public int HitCount { get; set; }
    public bool Favorite { get; set; }
    public string? MetaJson { get; set; }
    public string? SizeLabel { get; set; }
    public string? Project { get; set; }
    public List<string> Tags { get; set; } = new();
    public string? Blob { get; set; }
    public string? Thumb { get; set; }
}

public sealed record ArchiveExportResult(string Path, int ItemCount, int BlobCount, long ArchiveBytes);

public sealed record ArchiveImportResult(int Imported, int Skipped, int Failed);
