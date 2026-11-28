using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClipNest.Core.Abstractions;
using ClipNest.Core.Diagnostics;
using ClipNest.Core.Models;
using ClipNest.Core.Services;

namespace ClipNest.Archive;

/// <summary>
/// 整库数据包：manifest.json（全部条目、标签、分类、OCR 文本）+ blobs / thumbs。
/// 导入按 content_hash 去重，重复内容不新增，只合并标签。
/// </summary>
public sealed class ClipArchiveService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly IClipRepository _repository;
    private readonly IBlobStore _blobStore;

    public ClipArchiveService(IClipRepository repository, IBlobStore blobStore)
    {
        _repository = repository;
        _blobStore = blobStore;
    }

    public async Task<ArchiveExportResult> ExportAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        var items = await _repository.GetAllAsync(cancellationToken).ConfigureAwait(false);
        var summary = await _repository.GetFilterSummaryAsync(cancellationToken).ConfigureAwait(false);

        return await Task.Run(() =>
        {
            var manifest = new ArchiveManifest
            {
                ExportedAt = DateTimeOffset.Now,
                Tags = summary.Tags
                    .Select(tag => new ArchiveTag { Name = tag.Name, Color = tag.Color })
                    .ToList()
            };

            var blobCount = 0;
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            using (var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var archive = new ZipArchive(file, ZipArchiveMode.Create))
            {
                foreach (var item in items)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var dto = new ArchiveItem
                    {
                        ContentHash = item.ContentHash,
                        Type = item.Type.ToStorageValue(),
                        Title = item.Title,
                        TextContent = item.TextContent,
                        SourceApp = item.SourceApp,
                        SourceTitle = item.SourceTitle,
                        CreatedAt = item.CreatedAt.ToUnixTimeMilliseconds(),
                        LastSeenAt = item.LastSeenAt.ToUnixTimeMilliseconds(),
                        HitCount = item.HitCount,
                        Favorite = item.Favorite,
                        MetaJson = item.MetaJson,
                        SizeLabel = item.SizeLabel,
                        Project = item.Project,
                        Tags = item.Tags.ToList()
                    };

                    if (TryAddBlob(archive, item.BlobRelativePath, item.BlobPath, cancellationToken))
                    {
                        dto.Blob = NormalizeEntryName(item.BlobRelativePath!);
                        blobCount++;
                    }

                    if (TryAddBlob(archive, item.ThumbRelativePath, item.ThumbPath, cancellationToken))
                        dto.Thumb = NormalizeEntryName(item.ThumbRelativePath!);

                    manifest.Items.Add(dto);
                }

                var manifestEntry = archive.CreateEntry("manifest.json", CompressionLevel.Optimal);
                using var manifestStream = manifestEntry.Open();
                JsonSerializer.Serialize(manifestStream, manifest, JsonOptions);
            }

            return new ArchiveExportResult(path, items.Count, blobCount, new FileInfo(path).Length);
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<ArchiveImportResult> ImportAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!File.Exists(path)) throw new FileNotFoundException("找不到导入包", path);

        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var archive = new ZipArchive(file, ZipArchiveMode.Read);

        var manifestEntry = archive.GetEntry("manifest.json")
            ?? throw new InvalidDataException("包内缺少 manifest.json");

        ArchiveManifest manifest;
        using (var manifestStream = manifestEntry.Open())
        {
            manifest = JsonSerializer.Deserialize<ArchiveManifest>(manifestStream, JsonOptions)
                ?? throw new InvalidDataException("manifest.json 无效");
        }

        if (manifest.Version != 1)
            throw new InvalidDataException($"不支持的包版本：{manifest.Version}");

        var imported = 0;
        var skipped = 0;
        var failed = 0;

        foreach (var dto in manifest.Items ?? new List<ArchiveItem>())
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var hash = dto.ContentHash;
                if (string.IsNullOrWhiteSpace(hash))
                {
                    failed++;
                    continue;
                }

                var existing = await _repository.GetByHashAsync(hash, cancellationToken).ConfigureAwait(false);
                if (existing is not null)
                {
                    await AttachTagsAsync(existing.Id, dto.Tags, cancellationToken).ConfigureAwait(false);
                    skipped++;
                    continue;
                }

                string? blobId = null;
                if (TryGetSafeEntry(archive, dto.Blob, "blobs/", out var blobEntry) && blobEntry is not null)
                {
                    var bytes = await ReadEntryAsync(blobEntry, cancellationToken).ConfigureAwait(false);
                    var relativePath = await _blobStore
                        .SaveOriginalAsync(hash, bytes, ".png", cancellationToken)
                        .ConfigureAwait(false);

                    string? thumbRelativePath = null;
                    if (TryGetSafeEntry(archive, dto.Thumb, "thumbs/", out var thumbEntry) && thumbEntry is not null)
                    {
                        var thumbBytes = await ReadEntryAsync(thumbEntry, cancellationToken).ConfigureAwait(false);
                        thumbRelativePath = await _blobStore
                            .SaveThumbnailAsync(hash, thumbBytes, cancellationToken)
                            .ConfigureAwait(false);
                    }

                    await _repository.UpsertBlobAsync(new BlobRecord
                    {
                        Id = hash,
                        Mime = "image/png",
                        RelativePath = relativePath,
                        Bytes = bytes.Length,
                        ThumbRelativePath = thumbRelativePath
                    }, cancellationToken).ConfigureAwait(false);

                    blobId = hash;
                }

                var createdAt = dto.CreatedAt > 0
                    ? DateTimeOffset.FromUnixTimeMilliseconds(dto.CreatedAt)
                    : DateTimeOffset.UtcNow;
                var lastSeenAt = dto.LastSeenAt > 0
                    ? DateTimeOffset.FromUnixTimeMilliseconds(dto.LastSeenAt)
                    : createdAt;

                var item = new ClipItem
                {
                    Type = ClipTypeExtensions.FromStorageValue(dto.Type),
                    ContentHash = hash,
                    Title = dto.Title ?? string.Empty,
                    BlobId = blobId,
                    TextContent = dto.TextContent,
                    SourceApp = dto.SourceApp,
                    SourceTitle = dto.SourceTitle,
                    CreatedAt = createdAt,
                    LastSeenAt = lastSeenAt,
                    HitCount = dto.HitCount,
                    Favorite = dto.Favorite,
                    MetaJson = dto.MetaJson,
                    SizeLabel = dto.SizeLabel,
                    Project = ProjectName.Normalize(dto.Project)
                };

                var inserted = await _repository.InsertAsync(item, cancellationToken).ConfigureAwait(false);
                await AttachTagsAsync(inserted.Id, dto.Tags, cancellationToken).ConfigureAwait(false);
                imported++;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception exception)
            {
                failed++;
                AppLog.Warn($"导入条目失败：{exception.Message}");
            }
        }

        return new ArchiveImportResult(imported, skipped, failed);
    }

    private async Task AttachTagsAsync(long clipId, IEnumerable<string>? tags, CancellationToken cancellationToken)
    {
        foreach (var tag in (tags ?? Enumerable.Empty<string>()).Distinct(StringComparer.Ordinal))
        {
            if (TagName.Normalize(tag) is { } normalized)
                await _repository.AddTagAsync(clipId, normalized, cancellationToken).ConfigureAwait(false);
        }
    }

    private static bool TryAddBlob(
        ZipArchive archive,
        string? relativePath,
        string? absolutePath,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(relativePath) ||
            string.IsNullOrWhiteSpace(absolutePath) ||
            !File.Exists(absolutePath))
            return false;

        var entryName = NormalizeEntryName(relativePath);
        if (entryName.Contains("..", StringComparison.Ordinal)) return false;

        var entry = archive.CreateEntry(entryName, CompressionLevel.Fastest);
        using var entryStream = entry.Open();
        using var source = File.OpenRead(absolutePath);
        source.CopyTo(entryStream);
        cancellationToken.ThrowIfCancellationRequested();
        return true;
    }

    private static bool TryGetSafeEntry(
        ZipArchive archive,
        string? name,
        string prefix,
        out ZipArchiveEntry? entry)
    {
        entry = null;
        if (string.IsNullOrWhiteSpace(name)) return false;

        var normalized = NormalizeEntryName(name);
        if (!normalized.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return false;
        if (normalized.Contains("..", StringComparison.Ordinal)) return false;
        if (Path.IsPathRooted(normalized)) return false;

        entry = archive.GetEntry(normalized);
        return entry is not null;
    }

    private static async Task<byte[]> ReadEntryAsync(ZipArchiveEntry entry, CancellationToken cancellationToken)
    {
        await using var stream = entry.Open();
        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory, cancellationToken).ConfigureAwait(false);
        return memory.ToArray();
    }

    private static string NormalizeEntryName(string path) =>
        path.Replace('\\', '/').TrimStart('/');
}
