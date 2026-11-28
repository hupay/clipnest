using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ClipNest.Capture;
using ClipNest.Core.Models;
using ClipNest.Core.Services;
using ClipNest.Storage;
using Microsoft.Data.Sqlite;
using Path = System.IO.Path;

namespace ClipNest.SmokeTests;

/// <summary>
/// 真机冒烟测试：依赖 Windows 剪贴板与 STA 消息循环。
/// 默认跳过；设置 CLIPNEST_SMOKE=1 后运行，会短暂改写当前剪贴板文本。
/// </summary>
public sealed class ClipboardPipelineSmokeTests
{
    [Fact]
    public async Task Clipboard_Text_IsCaptured_AndDuplicateIsNotStored()
    {
        if (!OperatingSystem.IsWindows()) return;
        if (Environment.GetEnvironmentVariable("CLIPNEST_SMOKE") != "1") return;
        if (!Environment.UserInteractive) return;

        var root = Path.Combine(Path.GetTempPath(), "ClipNestSmoke", Guid.NewGuid().ToString("N"));
        var paths = new StoragePaths(root);
        paths.EnsureCreated();

        var repository = new SqliteClipRepository(paths);
        await repository.InitializeAsync();

        var blobStore = new FileBlobStore(paths);
        var ingestion = new ClipIngestionService(repository, blobStore);
        var pipeline = new CapturePipeline(ingestion);

        var marker = "ClipNest smoke " + Guid.NewGuid().ToString("N");
        var expectedHash = ContentHasher.ComputeText(marker);
        var firstCapture = new TaskCompletionSource<IngestResult>(TaskCreationOptions.RunContinuationsAsynchronously);

        pipeline.ItemIngested += (_, result) =>
        {
            if (result.Item.ContentHash == expectedHash)
                firstCapture.TrySetResult(result);
        };
        pipeline.Error += (_, exception) => firstCapture.TrySetException(exception);

        var originalText = TryGetClipboardText();

        try
        {
            pipeline.Start();
            await pipeline.Ready.WaitAsync(TimeSpan.FromSeconds(5));

            // 第一次复制：应新增一条
            SetClipboardText(marker);
            var first = await WaitAsync(firstCapture.Task, TimeSpan.FromSeconds(8));

            Assert.False(first.IsDuplicate);
            Assert.Equal(ClipType.Text, first.Item.Type);
            Assert.Contains(marker, first.Item.TextContent!);

            // 第二次复制同一内容：不新增行，只增加命中次数
            SetClipboardText(marker);
            await WaitUntilAsync(async () =>
            {
                var stored = await repository.GetByHashAsync(expectedHash);
                return stored is { HitCount: >= 1 };
            }, TimeSpan.FromSeconds(5));

            var matches = await repository.SearchAsync(new ClipQuery(marker));
            Assert.Single(matches);
            Assert.True(matches[0].HitCount >= 1);
        }
        finally
        {
            await pipeline.DisposeAsync();

            if (originalText is not null) SetClipboardText(originalText);
            else ClearClipboard();

            SqliteConnection.ClearAllPools();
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

    [Fact]
    public void ClipboardWriter_SetsText_AndSelfMarker()
    {
        if (!OperatingSystem.IsWindows()) return;
        if (Environment.GetEnvironmentVariable("CLIPNEST_SMOKE") != "1") return;
        if (!Environment.UserInteractive) return;

        var marker = "ClipNest writer " + Guid.NewGuid().ToString("N");
        var originalText = TryGetClipboardText();

        try
        {
            RunOnSta(() => ClipboardWriter.SetText(marker));
            Assert.Equal(marker, TryGetClipboardText());

            RunOnSta(() =>
            {
                var data = Clipboard.GetDataObject();
                Assert.NotNull(data);
                Assert.True(data!.GetDataPresent(ClipboardFormats.SelfMarker));
            });
        }
        finally
        {
            if (originalText is not null) SetClipboardText(originalText);
            else ClearClipboard();
        }
    }

    [Fact]
    public async Task ManualCapture_Works_WithoutRealtimeListener()
    {
        if (!OperatingSystem.IsWindows()) return;
        if (Environment.GetEnvironmentVariable("CLIPNEST_SMOKE") != "1") return;
        if (!Environment.UserInteractive) return;

        var root = Path.Combine(Path.GetTempPath(), "ClipNestSmoke", Guid.NewGuid().ToString("N"));
        var paths = new StoragePaths(root);
        paths.EnsureCreated();

        var repository = new SqliteClipRepository(paths);
        await repository.InitializeAsync();
        var blobStore = new FileBlobStore(paths);
        var ingestion = new ClipIngestionService(repository, blobStore);
        var pipeline = new CapturePipeline(ingestion);

        var marker = "ClipNest manual " + Guid.NewGuid().ToString("N");
        var expectedHash = ContentHasher.ComputeText(marker);
        var captured = new TaskCompletionSource<IngestResult>(TaskCreationOptions.RunContinuationsAsynchronously);

        pipeline.ItemIngested += (_, result) =>
        {
            if (result.Item.ContentHash == expectedHash)
                captured.TrySetResult(result);
        };
        pipeline.Error += (_, exception) => captured.TrySetException(exception);

        var originalText = TryGetClipboardText();

        try
        {
            pipeline.Start(realtime: false);
            SetClipboardText(marker);

            Assert.True(pipeline.CaptureNow());

            var result = await WaitAsync(captured.Task, TimeSpan.FromSeconds(8));
            Assert.False(result.IsDuplicate);
            Assert.Equal(marker, result.Item.TextContent);
            Assert.Equal(1, await repository.CountAsync());
        }
        finally
        {
            await pipeline.DisposeAsync();

            if (originalText is not null) SetClipboardText(originalText);
            else ClearClipboard();

            SqliteConnection.ClearAllPools();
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

    [Fact]
    public async Task ManualCapture_ImageFile_IsClassifiedAsImage()
    {
        if (!OperatingSystem.IsWindows()) return;
        if (Environment.GetEnvironmentVariable("CLIPNEST_SMOKE") != "1") return;
        if (!Environment.UserInteractive) return;

        var root = Path.Combine(Path.GetTempPath(), "ClipNestSmoke", Guid.NewGuid().ToString("N"));
        var paths = new StoragePaths(root);
        paths.EnsureCreated();

        var repository = new SqliteClipRepository(paths);
        await repository.InitializeAsync();
        var blobStore = new FileBlobStore(paths);
        var ingestion = new ClipIngestionService(repository, blobStore);
        var pipeline = new CapturePipeline(ingestion);

        var imagePath = Path.Combine(root, "smoke-image.png");
        RunOnSta(() =>
        {
            var bitmap = new WriteableBitmap(32, 16, 96, 96, PixelFormats.Bgra32, null);
            bitmap.Freeze();
            File.WriteAllBytes(imagePath, ImageEncoder.EncodePng(bitmap));
        });

        var captured = new TaskCompletionSource<IngestResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        pipeline.ItemIngested += (_, result) =>
        {
            if (result.Item.Type == ClipType.Image)
                captured.TrySetResult(result);
        };
        pipeline.Error += (_, exception) => captured.TrySetException(exception);

        var originalText = TryGetClipboardText();
        var originalFiles = TryGetClipboardFiles();

        try
        {
            pipeline.Start(realtime: false);
            SetClipboardFileDrop(imagePath);

            Assert.True(pipeline.CaptureNow());

            var result = await WaitAsync(captured.Task, TimeSpan.FromSeconds(8));
            Assert.False(result.IsDuplicate);
            Assert.Equal(ClipType.Image, result.Item.Type);
            Assert.Equal("smoke-image.png", result.Item.Title);
            Assert.False(string.IsNullOrWhiteSpace(result.Item.BlobId));
            Assert.Equal(1, await repository.CountAsync());
        }
        finally
        {
            await pipeline.DisposeAsync();

            if (originalFiles is not null) SetClipboardFileDrop(originalFiles);
            else if (originalText is not null) SetClipboardText(originalText);
            else ClearClipboard();

            SqliteConnection.ClearAllPools();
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

    [Fact]
    public async Task DroppedImageFile_IsIngestedAsImage()
    {
        if (!OperatingSystem.IsWindows()) return;
        if (Environment.GetEnvironmentVariable("CLIPNEST_SMOKE") != "1") return;

        var root = Path.Combine(Path.GetTempPath(), "ClipNestSmoke", Guid.NewGuid().ToString("N"));
        var paths = new StoragePaths(root);
        paths.EnsureCreated();

        var repository = new SqliteClipRepository(paths);
        await repository.InitializeAsync();
        var blobStore = new FileBlobStore(paths);
        var ingestion = new ClipIngestionService(repository, blobStore);

        var imagePath = Path.Combine(root, "drop-image.png");
        RunOnSta(() =>
        {
            var bitmap = new WriteableBitmap(40, 20, 96, 96, PixelFormats.Bgra32, null);
            bitmap.Freeze();
            File.WriteAllBytes(imagePath, ImageEncoder.EncodePng(bitmap));
        });

        try
        {
            var raw = DropFileClipBuilder.Build(new[] { imagePath }, DateTimeOffset.UtcNow, path =>
            {
                DropImagePayload? payload = null;
                RunOnSta(() =>
                {
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.UriSource = new Uri(path, UriKind.Absolute);
                    image.EndInit();
                    image.Freeze();
                    payload = new DropImagePayload(
                        ImageEncoder.EncodePng(image),
                        ImageEncoder.CreateThumbnail(image),
                        image.PixelWidth,
                        image.PixelHeight);
                });
                return payload;
            });

            Assert.NotNull(raw);
            var normalized = ClipNormalizer.Normalize(raw!);
            Assert.NotNull(normalized);
            Assert.Equal(ClipType.Image, normalized!.Type);

            var result = await ingestion.IngestAsync(normalized);
            Assert.False(result.IsDuplicate);
            Assert.Equal(ClipType.Image, result.Item.Type);
            Assert.Equal("drop-image.png", result.Item.Title);
            Assert.False(string.IsNullOrWhiteSpace(result.Item.BlobId));
            Assert.Equal(1, await repository.CountAsync());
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
                // 清理失败不影响测试结论
            }
        }
    }

    [Fact]
    public void ImageEncoder_EncodesPng_AndJpegThumbnail()
    {
        if (!OperatingSystem.IsWindows()) return;

        RunOnSta(() =>
        {
            var bitmap = new WriteableBitmap(40, 20, 96, 96, PixelFormats.Bgra32, null);
            bitmap.Freeze();

            var png = ImageEncoder.EncodePng(bitmap);
            Assert.True(png.Length > 8);
            Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, png.Take(4).ToArray());

            var thumbnail = ImageEncoder.CreateThumbnail(bitmap, maxEdge: 10);
            Assert.NotNull(thumbnail);
            Assert.True(thumbnail!.Length > 8);
            Assert.Equal(new byte[] { 0xFF, 0xD8, 0xFF }, thumbnail.Take(3).ToArray());

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = new MemoryStream(thumbnail);
            image.EndInit();

            Assert.True(Math.Max(image.PixelWidth, image.PixelHeight) <= 10);
        });
    }

    private static void SetClipboardText(string text) =>
        RunOnSta(() => Clipboard.SetText(text));

    private static void SetClipboardFileDrop(string path) =>
        SetClipboardFileDrop(new StringCollection { path });

    private static void SetClipboardFileDrop(StringCollection files) =>
        RunOnSta(() => Clipboard.SetFileDropList(files));

    private static StringCollection? TryGetClipboardFiles()
    {
        StringCollection? result = null;
        RunOnSta(() =>
        {
            try
            {
                result = Clipboard.ContainsFileDropList() ? Clipboard.GetFileDropList() : null;
            }
            catch
            {
                result = null;
            }
        });
        return result;
    }

    private static string? TryGetClipboardText()
    {
        string? result = null;
        RunOnSta(() =>
        {
            try
            {
                result = Clipboard.ContainsText() ? Clipboard.GetText() : null;
            }
            catch
            {
                result = null;
            }
        });
        return result;
    }

    private static void ClearClipboard() =>
        RunOnSta(() => Clipboard.Clear());

    private static void RunOnSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception exception)
            {
                error = exception;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (error is not null) throw error;
    }

    private static async Task<T> WaitAsync<T>(Task<T> task, TimeSpan timeout)
    {
        var completed = await Task.WhenAny(task, Task.Delay(timeout));
        if (completed != task) throw new TimeoutException("等待剪贴板采集超时");
        return await task;
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (await condition()) return;
            await Task.Delay(100);
        }

        throw new TimeoutException("等待条件超时");
    }
}
