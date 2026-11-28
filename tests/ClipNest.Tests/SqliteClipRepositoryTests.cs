using ClipNest.Core.Exceptions;
using ClipNest.Core.Models;
using ClipNest.Storage;
using Microsoft.Data.Sqlite;

namespace ClipNest.Tests;

public sealed class SqliteClipRepositoryTests
{
    [Fact]
    public async Task Insert_GetByHash_Touch_And_Stats_Work()
    {
        await WithRepositoryAsync(async repository =>
        {
            var created = DateTimeOffset.UtcNow.AddMinutes(-5);
            var inserted = await repository.InsertAsync(NewTextItem("hash-1", "hello", "hello world", created));
            Assert.True(inserted.Id > 0);

            var byHash = await repository.GetByHashAsync("hash-1");
            Assert.NotNull(byHash);
            Assert.Equal("hello", byHash!.Title);

            var seen = DateTimeOffset.UtcNow;
            Assert.True(await repository.TouchAsync(inserted.Id, seen));

            var touched = await repository.GetByIdAsync(inserted.Id);
            Assert.NotNull(touched);
            Assert.Equal(1, touched!.HitCount);
            Assert.Equal(seen.ToUnixTimeMilliseconds(), touched.LastSeenAt.ToUnixTimeMilliseconds());

            var stats = await repository.GetStatsAsync();
            Assert.Equal(1, stats.ItemCount);
            Assert.Equal(1, stats.DuplicateHits);
        });
    }

    [Fact]
    public async Task DuplicateHash_ThrowsClipAlreadyExists()
    {
        await WithRepositoryAsync(async repository =>
        {
            var item = NewTextItem("dup", "标题", "正文", DateTimeOffset.UtcNow);
            await repository.InsertAsync(item);

            await Assert.ThrowsAsync<ClipAlreadyExistsException>(async () =>
                await repository.InsertAsync(item with { Title = "另一个标题" }));
        });
    }

    [Fact]
    public async Task Search_FindsChineseSubstring_AndSupportsFilters()
    {
        await WithRepositoryAsync(async repository =>
        {
            var now = DateTimeOffset.UtcNow;
            await repository.InsertAsync(NewTextItem("h1", "登录页视觉稿", "登录页视觉稿深色版", now));
            await repository.InsertAsync(NewTextItem("h2", "SQL 去重", "SELECT content_hash FROM clip_item", now.AddSeconds(1)));
            await repository.InsertAsync(new ClipItem
            {
                Type = ClipType.Link,
                ContentHash = "h3",
                Title = "tailwindcss.com",
                TextContent = "https://tailwindcss.com/blog/tailwindcss-v4",
                CreatedAt = now.AddSeconds(2),
                LastSeenAt = now.AddSeconds(2),
                SizeLabel = "tailwindcss.com"
            });

            var threeChars = await repository.SearchAsync(new ClipQuery("视觉稿"));
            Assert.Single(threeChars);

            var twoChars = await repository.SearchAsync(new ClipQuery("视觉"));
            Assert.Single(twoChars);

            var links = await repository.SearchAsync(new ClipQuery(Type: ClipType.Link));
            Assert.Single(links);

            Assert.True(await repository.SetFavoriteAsync(links[0].Id, true));
            var favorites = await repository.SearchAsync(new ClipQuery(FavoriteOnly: true));
            Assert.Single(favorites);
            Assert.True(favorites[0].Favorite);
        });
    }

    [Fact]
    public async Task Delete_RemovesRow()
    {
        await WithRepositoryAsync(async repository =>
        {
            var inserted = await repository.InsertAsync(NewTextItem("del", "待删除", "内容", DateTimeOffset.UtcNow));
            Assert.True(await repository.DeleteAsync(inserted.Id));
            Assert.Null(await repository.GetByIdAsync(inserted.Id));
            Assert.Equal(0, await repository.CountAsync());
        });
    }

    [Fact]
    public async Task Search_OrdersByLastSeen()
    {
        await WithRepositoryAsync(async repository =>
        {
            var old = DateTimeOffset.UtcNow.AddHours(-2);
            var newer = DateTimeOffset.UtcNow;

            var first = await repository.InsertAsync(NewTextItem("a", "旧", "old", old));
            await repository.InsertAsync(NewTextItem("b", "新", "new", newer));
            await repository.TouchAsync(first.Id, DateTimeOffset.UtcNow.AddMinutes(1));

            var results = await repository.SearchAsync(new ClipQuery());
            Assert.Equal(2, results.Count);
            Assert.Equal("a", results[0].ContentHash);
        });
    }

    [Fact]
    public async Task BlobStore_WritesContentAddressedFile_AndDeletes()
    {
        var root = Path.Combine(Path.GetTempPath(), "ClipNestTests", Guid.NewGuid().ToString("N"));
        var paths = new StoragePaths(root);

        try
        {
            paths.EnsureCreated();
            var store = new FileBlobStore(paths);
            var hash = new string('a', 64);
            var payload = new byte[] { 1, 2, 3, 4 };

            var relative = await store.SaveOriginalAsync(hash, payload, ".png");

            Assert.Equal($"blobs/aa/aa/{hash}.png", relative);
            Assert.True(File.Exists(paths.Resolve(relative)));

            var read = await store.ReadAsync(relative);
            Assert.Equal(payload, read);

            await store.DeleteAsync(relative);
            Assert.False(File.Exists(paths.Resolve(relative)));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            try
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
            catch
            {
                // 测试清理失败不影响结果
            }
        }
    }

    [Fact]
    public async Task Tags_AddRemove_AndFilter()
    {
        await WithRepositoryAsync(async repository =>
        {
            var now = DateTimeOffset.UtcNow;
            var item = await repository.InsertAsync(NewTextItem("tag-1", "标题", "正文", now));

            await repository.AddTagAsync(item.Id, "工作");
            await repository.AddTagAsync(item.Id, "  #设计  ");

            var loaded = await repository.GetByIdAsync(item.Id);
            Assert.NotNull(loaded);
            Assert.Contains("工作", loaded!.Tags);
            Assert.Contains("设计", loaded.Tags);

            var byTag = await repository.SearchAsync(new ClipQuery(Tag: "工作"));
            Assert.Single(byTag);

            var summary = await repository.GetFilterSummaryAsync();
            Assert.Contains(summary.Tags, tag => tag.Name == "工作" && tag.Count == 1);

            await repository.RemoveTagAsync(item.Id, "工作");
            var after = await repository.GetByIdAsync(item.Id);
            Assert.NotNull(after);
            Assert.DoesNotContain("工作", after!.Tags);
            Assert.Contains("设计", after.Tags);
        });
    }

    [Fact]
    public async Task FilterSummary_ReturnsCounts()
    {
        await WithRepositoryAsync(async repository =>
        {
            var now = DateTimeOffset.Now;
            await repository.InsertAsync(new ClipItem
            {
                Type = ClipType.Text,
                ContentHash = "sum-1",
                Title = "今天",
                TextContent = "a",
                SourceApp = "Chrome",
                CreatedAt = now,
                LastSeenAt = now
            });
            await repository.InsertAsync(new ClipItem
            {
                Type = ClipType.Link,
                ContentHash = "sum-2",
                Title = "昨天",
                TextContent = "https://example.com",
                SourceApp = "Chrome",
                CreatedAt = now.AddDays(-1),
                LastSeenAt = now.AddDays(-1)
            });
            await repository.InsertAsync(new ClipItem
            {
                Type = ClipType.Image,
                ContentHash = "sum-3",
                Title = "更早",
                SourceApp = "VS Code",
                CreatedAt = now.AddDays(-3),
                LastSeenAt = now.AddDays(-3)
            });

            var summary = await repository.GetFilterSummaryAsync();

            Assert.Equal(3, summary.TotalCount);
            Assert.Equal(0, summary.FavoriteCount);
            Assert.Equal(1, summary.TypeCounts[ClipType.Link]);
            Assert.Contains(summary.Sources, source => source.Name == "Chrome" && source.Count == 2);
            Assert.Equal(1, summary.TodayCount);
            Assert.Equal(1, summary.YesterdayCount);
            Assert.Equal(1, summary.EarlierCount);
        });
    }

    [Fact]
    public async Task Search_FiltersBySourceAndTime()
    {
        await WithRepositoryAsync(async repository =>
        {
            var now = DateTimeOffset.Now;
            await repository.InsertAsync(new ClipItem
            {
                Type = ClipType.Text,
                ContentHash = "fs-1",
                Title = "今天",
                TextContent = "a",
                SourceApp = "Chrome",
                CreatedAt = now,
                LastSeenAt = now
            });
            await repository.InsertAsync(new ClipItem
            {
                Type = ClipType.Text,
                ContentHash = "fs-2",
                Title = "更早",
                TextContent = "b",
                SourceApp = "VS Code",
                CreatedAt = now.AddDays(-2),
                LastSeenAt = now.AddDays(-2)
            });

            var chrome = await repository.SearchAsync(new ClipQuery(SourceApp: "Chrome"));
            Assert.Single(chrome);

            var today = await repository.SearchAsync(new ClipQuery(Since: new DateTimeOffset(DateTime.Today)));
            Assert.Single(today);
            Assert.Equal("fs-1", today[0].ContentHash);

            var earlier = await repository.SearchAsync(new ClipQuery(Until: new DateTimeOffset(DateTime.Today)));
            Assert.Single(earlier);
            Assert.Equal("fs-2", earlier[0].ContentHash);
        });
    }

    [Fact]
    public async Task UpdateOcrText_MakesImageSearchable()
    {
        await WithRepositoryAsync(async repository =>
        {
            var now = DateTimeOffset.UtcNow;
            var item = await repository.InsertAsync(new ClipItem
            {
                Type = ClipType.Image,
                ContentHash = "ocr-1",
                Title = "图片",
                CreatedAt = now,
                LastSeenAt = now
            });

            await repository.UpdateOcrTextAsync(item.Id, "登录页视觉稿深色版");

            var loaded = await repository.GetByIdAsync(item.Id);
            Assert.NotNull(loaded);
            Assert.Equal("登录页视觉稿深色版", loaded!.TextContent);

            var search = await repository.SearchAsync(new ClipQuery("视觉稿"));
            Assert.Single(search);
            Assert.Equal(item.Id, search[0].Id);
        });
    }

    [Fact]
    public async Task DeleteBlob_RemovesRow()
    {
        var root = Path.Combine(Path.GetTempPath(), "ClipNestTests", Guid.NewGuid().ToString("N"));
        var paths = new StoragePaths(root);

        try
        {
            var repository = new SqliteClipRepository(paths);
            await repository.InitializeAsync();
            await repository.UpsertBlobAsync(new BlobRecord
            {
                Id = "blob-1",
                Mime = "image/png",
                RelativePath = "blobs/x.png",
                Bytes = 10
            });

            await repository.DeleteBlobAsync("blob-1");

            await using var connection = new SqliteConnection($"Data Source={paths.DatabasePath}");
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM blob WHERE id = 'blob-1';";
            var count = Convert.ToInt32(await command.ExecuteScalarAsync());
            Assert.Equal(0, count);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            try
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
            catch
            {
                // 测试清理失败不影响结果
            }
        }
    }

    [Fact]
    public async Task SetProject_AndFilter()
    {
        await WithRepositoryAsync(async repository =>
        {
            var item = await repository.InsertAsync(NewTextItem("proj-1", "标题", "正文", DateTimeOffset.UtcNow));

            await repository.SetProjectAsync(item.Id, "  项目A  ");

            var loaded = await repository.GetByIdAsync(item.Id);
            Assert.NotNull(loaded);
            Assert.Equal("项目A", loaded!.Project);

            var byProject = await repository.SearchAsync(new ClipQuery(Project: "项目A"));
            Assert.Single(byProject);

            var summary = await repository.GetFilterSummaryAsync();
            Assert.Contains(summary.Projects, project => project.Name == "项目A" && project.Count == 1);

            await repository.SetProjectAsync(item.Id, null);
            var after = await repository.GetByIdAsync(item.Id);
            Assert.Null(after!.Project);
        });
    }

    [Fact]
    public async Task UpdateAsVideo_ReclassifiesFile()
    {
        await WithRepositoryAsync(async repository =>
        {
            var now = DateTimeOffset.UtcNow;
            var file = await repository.InsertAsync(new ClipItem
            {
                Type = ClipType.File,
                ContentHash = "video-file",
                Title = "clip.mp4",
                TextContent = "C:\\clip.mp4",
                CreatedAt = now,
                LastSeenAt = now
            });

            var hash = new string('c', 64);
            await repository.UpsertBlobAsync(new BlobRecord
            {
                Id = hash,
                Mime = "image/png",
                RelativePath = $"blobs/cc/cc/{hash}.png",
                Bytes = 10
            });

            await repository.UpdateAsVideoAsync(
                file.Id, hash, hash, "clip.mp4", "C:\\clip.mp4", "{\"durationMs\":5000}", "00:05");

            var loaded = await repository.GetByIdAsync(file.Id);
            Assert.NotNull(loaded);
            Assert.Equal(ClipType.Video, loaded!.Type);
            Assert.Equal(hash, loaded.BlobId);
            Assert.Equal("00:05", loaded.SizeLabel);
        });
    }

    [Fact]
    public async Task UpdateAsImage_ReclassifiesFile()
    {
        await WithRepositoryAsync(async repository =>
        {
            var now = DateTimeOffset.UtcNow;
            var file = await repository.InsertAsync(new ClipItem
            {
                Type = ClipType.File,
                ContentHash = "file-hash",
                Title = "img.jpg",
                TextContent = "C:\\img.jpg",
                CreatedAt = now,
                LastSeenAt = now
            });

            var hash = new string('b', 64);
            await repository.UpsertBlobAsync(new BlobRecord
            {
                Id = hash,
                Mime = "image/png",
                RelativePath = $"blobs/bb/bb/{hash}.png",
                Bytes = 10
            });

            await repository.UpdateAsImageAsync(file.Id, hash, hash, "img.jpg", "{}", "100×50");

            var loaded = await repository.GetByIdAsync(file.Id);
            Assert.NotNull(loaded);
            Assert.Equal(ClipType.Image, loaded!.Type);
            Assert.Equal(hash, loaded.ContentHash);
            Assert.Equal(hash, loaded.BlobId);
            Assert.Null(loaded.TextContent);
        });
    }

    private static ClipItem NewTextItem(string hash, string title, string text, DateTimeOffset createdAt) => new()
    {
        Type = ClipType.Text,
        ContentHash = hash,
        Title = title,
        TextContent = text,
        CreatedAt = createdAt,
        LastSeenAt = createdAt,
        SizeLabel = $"{text.Length} 字"
    };

    private static async Task WithRepositoryAsync(Func<SqliteClipRepository, Task> action)
    {
        var root = Path.Combine(Path.GetTempPath(), "ClipNestTests", Guid.NewGuid().ToString("N"));
        var paths = new StoragePaths(root);

        try
        {
            var repository = new SqliteClipRepository(paths);
            await repository.InitializeAsync();
            await action(repository);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            try
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
            catch
            {
                // 测试清理失败不影响结果
            }
        }
    }
}
