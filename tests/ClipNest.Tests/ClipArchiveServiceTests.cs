using ClipNest.Archive;
using ClipNest.Core.Models;
using ClipNest.Core.Services;
using ClipNest.Storage;
using Microsoft.Data.Sqlite;

namespace ClipNest.Tests;

public sealed class ClipArchiveServiceTests
{
    [Fact]
    public async Task ExportAndImport_PreservesItemsTagsAndBlobs()
    {
        var root = Path.Combine(Path.GetTempPath(), "ClipNestTests", Guid.NewGuid().ToString("N"));
        var sourceRoot = Path.Combine(root, "source");
        var targetRoot = Path.Combine(root, "target");

        try
        {
            var sourcePaths = new StoragePaths(sourceRoot);
            var sourceRepository = new SqliteClipRepository(sourcePaths);
            await sourceRepository.InitializeAsync();
            var sourceBlobs = new FileBlobStore(sourcePaths);
            var now = DateTimeOffset.UtcNow;

            var text = await sourceRepository.InsertAsync(new ClipItem
            {
                Type = ClipType.Text,
                ContentHash = ContentHasher.ComputeText("hello"),
                Title = "你好",
                TextContent = "hello",
                CreatedAt = now,
                LastSeenAt = now
            });
            await sourceRepository.AddTagAsync(text.Id, "工作");
            await sourceRepository.SetProjectAsync(text.Id, "项目A");

            var hash = new string('a', 64);
            var bytes = new byte[] { 1, 2, 3, 4 };
            var relative = await sourceBlobs.SaveOriginalAsync(hash, bytes, ".png");
            var thumbRelative = await sourceBlobs.SaveThumbnailAsync(hash, bytes);
            await sourceRepository.UpsertBlobAsync(new BlobRecord
            {
                Id = hash,
                Mime = "image/png",
                RelativePath = relative,
                Bytes = bytes.Length,
                ThumbRelativePath = thumbRelative
            });
            var image = await sourceRepository.InsertAsync(new ClipItem
            {
                Type = ClipType.Image,
                ContentHash = hash,
                Title = "图片",
                BlobId = hash,
                CreatedAt = now,
                LastSeenAt = now
            });
            await sourceRepository.AddTagAsync(image.Id, "设计");

            var exporter = new ClipArchiveService(sourceRepository, sourceBlobs);
            var zipPath = Path.Combine(root, "export.zip");
            var export = await exporter.ExportAsync(zipPath);

            Assert.Equal(2, export.ItemCount);
            Assert.Equal(1, export.BlobCount);
            Assert.True(export.ArchiveBytes > 0);

            var targetPaths = new StoragePaths(targetRoot);
            var targetRepository = new SqliteClipRepository(targetPaths);
            await targetRepository.InitializeAsync();
            var targetBlobs = new FileBlobStore(targetPaths);
            var importer = new ClipArchiveService(targetRepository, targetBlobs);

            var import = await importer.ImportAsync(zipPath);
            Assert.Equal(2, import.Imported);
            Assert.Equal(0, import.Skipped);
            Assert.Equal(0, import.Failed);

            var all = await targetRepository.GetAllAsync();
            Assert.Equal(2, all.Count);

            var importedText = all.Single(item => item.Type == ClipType.Text);
            Assert.Contains("工作", importedText.Tags);
            Assert.Equal("项目A", importedText.Project);

            var importedImage = all.Single(item => item.Type == ClipType.Image);
            Assert.Contains("设计", importedImage.Tags);
            Assert.NotNull(importedImage.BlobPath);
            Assert.True(File.Exists(importedImage.BlobPath));

            var again = await importer.ImportAsync(zipPath);
            Assert.Equal(0, again.Imported);
            Assert.Equal(2, again.Skipped);
            Assert.Equal(0, again.Failed);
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
