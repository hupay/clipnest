using ClipNest.Core.Models;

namespace ClipNest.Core.Abstractions;

public interface IClipRepository
{
    Task InitializeAsync(CancellationToken cancellationToken = default);

    Task<ClipItem?> GetByHashAsync(string contentHash, CancellationToken cancellationToken = default);

    Task<ClipItem?> GetByIdAsync(long id, CancellationToken cancellationToken = default);

    Task<ClipItem> InsertAsync(ClipItem item, CancellationToken cancellationToken = default);

    /// <summary>重复命中：只更新时间与命中次数，不新增行。</summary>
    Task<bool> TouchAsync(long id, DateTimeOffset seenAt, CancellationToken cancellationToken = default);

    Task<bool> SetFavoriteAsync(long id, bool favorite, CancellationToken cancellationToken = default);

    Task SetProjectAsync(long id, string? project, CancellationToken cancellationToken = default);

    Task<bool> DeleteAsync(long id, CancellationToken cancellationToken = default);

    Task DeleteBlobAsync(string blobId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ClipItem>> SearchAsync(ClipQuery query, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ClipItem>> GetAllAsync(CancellationToken cancellationToken = default);

    Task<int> CountAsync(CancellationToken cancellationToken = default);

    Task<StorageStats> GetStatsAsync(CancellationToken cancellationToken = default);

    Task UpsertBlobAsync(BlobRecord blob, CancellationToken cancellationToken = default);

    /// <summary>图片 OCR 完成后把识别文本写入 text_content，FTS 触发器会自动更新索引。</summary>
    Task UpdateOcrTextAsync(long id, string text, CancellationToken cancellationToken = default);

    /// <summary>把已存的图片文件条目重新归类为图片，挂上内容寻址 Blob。</summary>
    Task UpdateAsImageAsync(
        long id,
        string contentHash,
        string blobId,
        string title,
        string metaJson,
        string sizeLabel,
        CancellationToken cancellationToken = default);

    /// <summary>把文件条目重新归类为视频，写入封面帧 Blob。</summary>
    Task UpdateAsVideoAsync(
        long id,
        string contentHash,
        string blobId,
        string title,
        string text,
        string metaJson,
        string sizeLabel,
        CancellationToken cancellationToken = default);

    Task AddTagAsync(long clipId, string tagName, CancellationToken cancellationToken = default);

    Task RemoveTagAsync(long clipId, string tagName, CancellationToken cancellationToken = default);

    Task<FilterSummary> GetFilterSummaryAsync(CancellationToken cancellationToken = default);
}

public sealed record StorageStats(int ItemCount, long DatabaseBytes, int DuplicateHits);
