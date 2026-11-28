using ClipNest.Core.Abstractions;
using ClipNest.Core.Exceptions;
using ClipNest.Core.Models;

namespace ClipNest.Core.Services;

/// <summary>
/// 入库服务：哈希命中即视为重复，只更新 last_seen_at / hit_count，绝不新增行或复制文件。
/// 并发下由数据库唯一索引兜底。
/// </summary>
public sealed class ClipIngestionService
{
    private readonly IClipRepository _repository;
    private readonly IBlobStore _blobStore;

    public ClipIngestionService(IClipRepository repository, IBlobStore blobStore)
    {
        _repository = repository;
        _blobStore = blobStore;
    }

    public event EventHandler<IngestResult>? ItemIngested;

    public async Task<IngestResult> IngestAsync(NormalizedClip clip, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(clip);

        var existing = await _repository
            .GetByHashAsync(clip.ContentHash, cancellationToken)
            .ConfigureAwait(false);

        if (existing is not null)
            return await PublishDuplicateAsync(existing, clip.CapturedAt, cancellationToken).ConfigureAwait(false);

        string? blobId = null;
        if ((clip.Type == ClipType.Image || clip.Type == ClipType.Video) && clip.ImagePng is { Length: > 0 })
        {
            var relativePath = await _blobStore
                .SaveOriginalAsync(clip.ContentHash, clip.ImagePng, ".png", cancellationToken)
                .ConfigureAwait(false);

            string? thumbnailPath = null;
            if (clip.Thumbnail is { Length: > 0 })
            {
                thumbnailPath = await _blobStore
                    .SaveThumbnailAsync(clip.ContentHash, clip.Thumbnail, cancellationToken)
                    .ConfigureAwait(false);
            }

            blobId = clip.ContentHash;
            await _repository.UpsertBlobAsync(new BlobRecord
            {
                Id = blobId,
                Mime = "image/png",
                RelativePath = relativePath,
                Bytes = clip.ImagePng.Length,
                Width = clip.ImageWidth,
                Height = clip.ImageHeight,
                ThumbRelativePath = thumbnailPath
            }, cancellationToken).ConfigureAwait(false);
        }

        var item = new ClipItem
        {
            Type = clip.Type,
            ContentHash = clip.ContentHash,
            Title = clip.Title,
            BlobId = blobId,
            TextContent = clip.TextContent,
            SourceApp = clip.SourceApp,
            SourceTitle = clip.SourceTitle,
            CreatedAt = clip.CapturedAt,
            LastSeenAt = clip.CapturedAt,
            HitCount = 0,
            Favorite = false,
            MetaJson = clip.MetaJson,
            SizeLabel = clip.SizeLabel
        };

        ClipItem inserted;
        try
        {
            inserted = await _repository.InsertAsync(item, cancellationToken).ConfigureAwait(false);
        }
        catch (ClipAlreadyExistsException)
        {
            // 并发写入时唯一索引兜底：仍然不新增，只更新命中信息
            var raced = await _repository
                .GetByHashAsync(clip.ContentHash, cancellationToken)
                .ConfigureAwait(false);

            if (raced is null) throw;
            return await PublishDuplicateAsync(raced, clip.CapturedAt, cancellationToken).ConfigureAwait(false);
        }

        var result = new IngestResult(inserted, false);
        ItemIngested?.Invoke(this, result);
        return result;
    }

    private async Task<IngestResult> PublishDuplicateAsync(
        ClipItem existing,
        DateTimeOffset seenAt,
        CancellationToken cancellationToken)
    {
        await _repository.TouchAsync(existing.Id, seenAt, cancellationToken).ConfigureAwait(false);

        var result = new IngestResult(
            existing with { LastSeenAt = seenAt, HitCount = existing.HitCount + 1 },
            IsDuplicate: true);

        ItemIngested?.Invoke(this, result);
        return result;
    }
}
