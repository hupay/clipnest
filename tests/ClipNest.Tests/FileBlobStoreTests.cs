using ClipNest.Storage;

namespace ClipNest.Tests;

public sealed class FileBlobStoreTests
{
    private static readonly byte[] JpegHeader = { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46 };
    private static readonly byte[] PngHeader = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    [Theory]
    [InlineData(".jpg")]
    [InlineData(".png")]
    public async Task SaveThumbnail_UsesExtensionThatMatchesImageHeader(string expectedExtension)
    {
        var root = Path.Combine(Path.GetTempPath(), "ClipNestTests", Guid.NewGuid().ToString("N"));

        try
        {
            var paths = new StoragePaths(root);
            var store = new FileBlobStore(paths);
            var bytes = expectedExtension == ".jpg" ? JpegHeader : PngHeader;
            var hash = new string('a', 64);

            var relative = await store.SaveThumbnailAsync(hash, bytes);

            Assert.EndsWith(expectedExtension, relative, StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(paths.Resolve(relative)));
            Assert.Equal(bytes, await File.ReadAllBytesAsync(paths.Resolve(relative)));
        }
        finally
        {
            TryDeleteDirectory(root);
        }
    }

    [Fact]
    public async Task SaveThumbnail_FallsBackToPngForUnknownHeader()
    {
        var root = Path.Combine(Path.GetTempPath(), "ClipNestTests", Guid.NewGuid().ToString("N"));

        try
        {
            var store = new FileBlobStore(new StoragePaths(root));

            var relative = await store.SaveThumbnailAsync(new string('b', 64), new byte[] { 1, 2, 3, 4 });

            Assert.EndsWith(".png", relative, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            TryDeleteDirectory(root);
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, true);
        }
        catch
        {
            // 清理失败不影响测试结论
        }
    }
}
