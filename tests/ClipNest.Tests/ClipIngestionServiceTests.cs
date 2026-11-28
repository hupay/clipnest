using ClipNest.Core.Abstractions;
using ClipNest.Core.Models;
using ClipNest.Core.Services;

namespace ClipNest.Tests;

public sealed class ClipIngestionServiceTests
{
    [Fact]
    public async Task Duplicate_IsNotInserted_AndHitCountIncrements()
    {
        var repository = new FakeClipRepository();
        var blobStore = new FakeBlobStore();
        var service = new ClipIngestionService(repository, blobStore);
        var events = new List<IngestResult>();
        service.ItemIngested += (_, result) => events.Add(result);

        var now = DateTimeOffset.UtcNow;
        var clip = new NormalizedClip
        {
            Type = ClipType.Text,
            ContentHash = ContentHasher.ComputeText("body"),
            Title = "标题",
            TextContent = "body",
            CapturedAt = now
        };

        var first = await service.IngestAsync(clip);
        var second = await service.IngestAsync(clip with { CapturedAt = now.AddSeconds(5) });

        Assert.False(first.IsDuplicate);
        Assert.True(second.IsDuplicate);
        Assert.Equal(1, repository.InsertCount);
        Assert.Equal(1, second.Item.HitCount);
        Assert.Equal(1, repository.Items[0].HitCount);
        Assert.Equal(2, events.Count);
    }

    [Fact]
    public async Task Image_SavesOriginalAndThumbnail_BeforeInsert()
    {
        var repository = new FakeClipRepository();
        var blobStore = new FakeBlobStore();
        var service = new ClipIngestionService(repository, blobStore);

        var hash = new string('b', 64);
        var clip = new NormalizedClip
        {
            Type = ClipType.Image,
            ContentHash = hash,
            Title = "图片 10×10",
            ImagePng = new byte[] { 1, 2, 3 },
            Thumbnail = new byte[] { 4, 5 },
            ImageWidth = 10,
            ImageHeight = 10,
            CapturedAt = DateTimeOffset.UtcNow
        };

        var result = await service.IngestAsync(clip);

        Assert.False(result.IsDuplicate);
        Assert.Equal(1, blobStore.OriginalSaves);
        Assert.Equal(1, blobStore.ThumbnailSaves);
        Assert.Equal(1, repository.BlobUpserts);
        Assert.Equal(hash, repository.Items[0].BlobId);
    }

    [Fact]
    public async Task DuplicateImage_DoesNotSaveBlobAgain()
    {
        var repository = new FakeClipRepository();
        var blobStore = new FakeBlobStore();
        var service = new ClipIngestionService(repository, blobStore);

        var clip = new NormalizedClip
        {
            Type = ClipType.Image,
            ContentHash = new string('c', 64),
            Title = "图片",
            ImagePng = new byte[] { 1 },
            CapturedAt = DateTimeOffset.UtcNow
        };

        await service.IngestAsync(clip);
        await service.IngestAsync(clip);

        Assert.Equal(1, blobStore.OriginalSaves);
        Assert.Equal(1, repository.InsertCount);
        Assert.Equal(1, repository.Items[0].HitCount);
    }
}

internal sealed class FakeClipRepository : IClipRepository
{
    private long _nextId = 1;

    public List<ClipItem> Items { get; } = new();
    public int InsertCount { get; private set; }
    public int BlobUpserts { get; private set; }

    public Task InitializeAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task<ClipItem?> GetByHashAsync(string contentHash, CancellationToken cancellationToken = default) =>
        Task.FromResult(Items.FirstOrDefault(item => item.ContentHash == contentHash));

    public Task<ClipItem?> GetByIdAsync(long id, CancellationToken cancellationToken = default) =>
        Task.FromResult(Items.FirstOrDefault(item => item.Id == id));

    public Task<ClipItem> InsertAsync(ClipItem item, CancellationToken cancellationToken = default)
    {
        var inserted = item with { Id = _nextId++ };
        Items.Add(inserted);
        InsertCount++;
        return Task.FromResult(inserted);
    }

    public Task<bool> TouchAsync(long id, DateTimeOffset seenAt, CancellationToken cancellationToken = default)
    {
        var index = Items.FindIndex(item => item.Id == id);
        if (index < 0) return Task.FromResult(false);

        Items[index] = Items[index] with
        {
            LastSeenAt = seenAt,
            HitCount = Items[index].HitCount + 1
        };
        return Task.FromResult(true);
    }

    public Task<bool> SetFavoriteAsync(long id, bool favorite, CancellationToken cancellationToken = default)
    {
        var index = Items.FindIndex(item => item.Id == id);
        if (index < 0) return Task.FromResult(false);

        Items[index] = Items[index] with { Favorite = favorite };
        return Task.FromResult(true);
    }

    public Task SetProjectAsync(long id, string? project, CancellationToken cancellationToken = default)
    {
        var index = Items.FindIndex(item => item.Id == id);
        if (index >= 0) Items[index] = Items[index] with { Project = ProjectName.Normalize(project) };
        return Task.CompletedTask;
    }

    public Task<bool> DeleteAsync(long id, CancellationToken cancellationToken = default) =>
        Task.FromResult(Items.RemoveAll(item => item.Id == id) > 0);

    public Task DeleteBlobAsync(string blobId, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task<IReadOnlyList<ClipItem>> SearchAsync(ClipQuery query, CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ClipItem>>(Items.ToList());

    public Task<IReadOnlyList<ClipItem>> GetAllAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<ClipItem>>(Items.ToList());

    public Task<int> CountAsync(CancellationToken cancellationToken = default) => Task.FromResult(Items.Count);

    public Task<StorageStats> GetStatsAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new StorageStats(Items.Count, 0, Items.Sum(item => item.HitCount)));

    public Task UpsertBlobAsync(BlobRecord blob, CancellationToken cancellationToken = default)
    {
        BlobUpserts++;
        return Task.CompletedTask;
    }

    public Task AddTagAsync(long clipId, string tagName, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task UpdateOcrTextAsync(long id, string text, CancellationToken cancellationToken = default)
    {
        var index = Items.FindIndex(item => item.Id == id);
        if (index >= 0) Items[index] = Items[index] with { TextContent = text };
        return Task.CompletedTask;
    }

    public Task UpdateAsImageAsync(
        long id,
        string contentHash,
        string blobId,
        string title,
        string metaJson,
        string sizeLabel,
        CancellationToken cancellationToken = default)
    {
        var index = Items.FindIndex(item => item.Id == id);
        if (index >= 0)
        {
            Items[index] = Items[index] with
            {
                Type = ClipType.Image,
                ContentHash = contentHash,
                BlobId = blobId,
                Title = title,
                TextContent = null,
                MetaJson = metaJson,
                SizeLabel = sizeLabel
            };
        }
        return Task.CompletedTask;
    }

    public Task UpdateAsVideoAsync(
        long id,
        string contentHash,
        string blobId,
        string title,
        string text,
        string metaJson,
        string sizeLabel,
        CancellationToken cancellationToken = default)
    {
        var index = Items.FindIndex(item => item.Id == id);
        if (index >= 0)
        {
            Items[index] = Items[index] with
            {
                Type = ClipType.Video,
                ContentHash = contentHash,
                BlobId = blobId,
                Title = title,
                TextContent = text,
                MetaJson = metaJson,
                SizeLabel = sizeLabel
            };
        }
        return Task.CompletedTask;
    }

    public Task RemoveTagAsync(long clipId, string tagName, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public Task<FilterSummary> GetFilterSummaryAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new FilterSummary(
            Items.Count,
            Items.Count(item => item.Favorite),
            new Dictionary<ClipType, int>(),
            Array.Empty<TagCount>(),
            Array.Empty<SourceCount>(),
            Array.Empty<ProjectCount>(),
            0,
            0,
            0));
}

internal sealed class FakeBlobStore : IBlobStore
{
    public int OriginalSaves { get; private set; }
    public int ThumbnailSaves { get; private set; }

    public Task<string> SaveOriginalAsync(string hash, byte[] bytes, string extension, CancellationToken cancellationToken = default)
    {
        OriginalSaves++;
        return Task.FromResult($"blobs/{hash}{extension}");
    }

    public Task<string> SaveThumbnailAsync(string hash, byte[] bytes, CancellationToken cancellationToken = default)
    {
        ThumbnailSaves++;
        return Task.FromResult($"thumbs/{hash}.png");
    }

    public Task<byte[]?> ReadAsync(string relativePath, CancellationToken cancellationToken = default) =>
        Task.FromResult<byte[]?>(null);

    public Task DeleteAsync(string? relativePath, CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public string GetAbsolutePath(string relativePath) => relativePath;
}
