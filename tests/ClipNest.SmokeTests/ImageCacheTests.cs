using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClipNest.App.Services;

namespace ClipNest.SmokeTests;

public sealed class ImageCacheTests
{
    [Fact]
    public void Decode_ReturnsFrozenBitmap_WithRequestedWidth()
    {
        if (!OperatingSystem.IsWindows()) return;

        var root = CreateRoot();
        try
        {
            var path = CreatePng(root, 64, 32);

            var bitmap = ImageCache.Decode(path, 32);

            Assert.NotNull(bitmap);
            Assert.True(bitmap!.IsFrozen);
            Assert.Equal(32, bitmap.PixelWidth);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void GetOrAdd_ReturnsCachedInstanceOnSecondCall()
    {
        if (!OperatingSystem.IsWindows()) return;

        var root = CreateRoot();
        try
        {
            var path = CreatePng(root, 64, 32);
            var cache = new ImageCache(1024 * 1024);

            var first = cache.GetOrAdd(path, 32);
            var second = cache.GetOrAdd(path, 32);

            Assert.NotNull(first);
            Assert.Same(first, second);
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public void Add_EvictsLeastRecentlyUsedWhenOverBudget()
    {
        if (!OperatingSystem.IsWindows()) return;

        var root = CreateRoot();
        try
        {
            var paths = new[] { CreatePng(root, 60, 60), CreatePng(root, 60, 60), CreatePng(root, 60, 60) };
            // 每张 60×60 BGRA32 约 14.4KB，3 万字节预算只放得下两张
            var cache = new ImageCache(30_000);

            foreach (var path in paths)
            {
                var bitmap = ImageCache.Decode(path, 0);
                Assert.NotNull(bitmap);
                cache.Add(path, 0, bitmap!);
            }

            Assert.Null(cache.TryGet(paths[0], 0));
            Assert.NotNull(cache.TryGet(paths[1], 0));
            Assert.NotNull(cache.TryGet(paths[2], 0));
        }
        finally
        {
            TryDelete(root);
        }
    }

    [Fact]
    public async Task Preload_DecodesInBackground()
    {
        if (!OperatingSystem.IsWindows()) return;

        var root = CreateRoot();
        try
        {
            var paths = new[] { CreatePng(root, 64, 32), CreatePng(root, 64, 32), CreatePng(root, 64, 32) };
            var cache = new ImageCache(1024 * 1024);

            cache.Preload(paths, 32, CancellationToken.None);

            var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
            while (DateTime.UtcNow < deadline && paths.Any(path => cache.TryGet(path, 32) is null))
                await Task.Delay(20);

            Assert.All(paths, path => Assert.NotNull(cache.TryGet(path, 32)));
        }
        finally
        {
            TryDelete(root);
        }
    }

    private static string CreateRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "ClipNestImageCache", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static string CreatePng(string root, int width, int height)
    {
        var path = Path.Combine(root, Guid.NewGuid().ToString("N") + ".png");

        StaTest.Run(() =>
        {
            var bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(path);
            encoder.Save(stream);
        });

        return path;
    }

    private static void TryDelete(string root)
    {
        try
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
        catch
        {
            // 清理失败不影响测试结论
        }
    }
}
