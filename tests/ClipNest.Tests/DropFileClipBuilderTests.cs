using System.IO;
using ClipNest.Core.Models;
using ClipNest.Core.Services;

namespace ClipNest.Tests;

public sealed class DropFileClipBuilderTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "ClipNestDropTests",
        Guid.NewGuid().ToString("N"));

    public DropFileClipBuilderTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root)) Directory.Delete(_root, true);
        }
        catch
        {
            // 清理失败不影响测试结论
        }
    }

    [Fact]
    public void SingleImageFile_UsesLoader_AndBecomesImage()
    {
        var imagePath = Path.Combine(_root, "photo.png");
        File.WriteAllBytes(imagePath, new byte[] { 1, 2, 3 });
        var payload = new DropImagePayload(new byte[] { 9, 9, 9 }, new byte[] { 8 }, 120, 80);

        var raw = DropFileClipBuilder.Build(new[] { imagePath }, DateTimeOffset.UtcNow, _ => payload);

        Assert.NotNull(raw);
        Assert.Equal("拖入", raw!.SourceApp);
        Assert.Single(raw.Files!);

        var normalized = ClipNormalizer.Normalize(raw);
        Assert.NotNull(normalized);
        Assert.Equal(ClipType.Image, normalized!.Type);
        Assert.Equal("photo.png", normalized.Title);
        Assert.Equal(payload.Png, normalized.ImagePng);
        Assert.Equal(120, normalized.ImageWidth);
    }

    [Fact]
    public async Task SingleVideoFile_UsesVideoLoader_AndBecomesVideo()
    {
        var video = Path.Combine(_root, "clip.mp4");
        File.WriteAllBytes(video, new byte[] { 1, 2, 3 });
        var payload = new DropImagePayload(new byte[] { 9 }, null, 1920, 1080, 5000);

        var raw = await DropFileClipBuilder.BuildAsync(
            new[] { video },
            DateTimeOffset.UtcNow,
            videoLoader: _ => Task.FromResult<DropImagePayload?>(payload));

        Assert.NotNull(raw);
        Assert.Equal(5000, raw!.VideoDurationMs);

        var normalized = ClipNormalizer.Normalize(raw);
        Assert.NotNull(normalized);
        Assert.Equal(ClipType.Video, normalized!.Type);
        Assert.Equal(payload.Png, normalized.ImagePng);
        Assert.Equal("clip.mp4", normalized.Title);
    }

    [Fact]
    public void MultipleFiles_BecomeFileItem()
    {
        var first = Path.Combine(_root, "a.txt");
        var second = Path.Combine(_root, "b.pdf");
        File.WriteAllText(first, "hello");
        File.WriteAllText(second, "world");
        var loaderCalled = false;

        var raw = DropFileClipBuilder.Build(new[] { first, second }, DateTimeOffset.UtcNow, _ =>
        {
            loaderCalled = true;
            return new DropImagePayload(new byte[] { 1 }, null, 1, 1);
        });

        Assert.NotNull(raw);
        Assert.False(loaderCalled);
        Assert.Equal(2, raw!.Files!.Count);

        var normalized = ClipNormalizer.Normalize(raw);
        Assert.NotNull(normalized);
        Assert.Equal(ClipType.File, normalized!.Type);
        Assert.Equal("2 个文件", normalized.Title);
        Assert.Contains(first, normalized.TextContent);
    }

    [Fact]
    public void MissingPaths_AreIgnored()
    {
        var raw = DropFileClipBuilder.Build(
            new[] { Path.Combine(_root, "missing-" + Guid.NewGuid().ToString("N")) },
            DateTimeOffset.UtcNow);

        Assert.Null(raw);
    }

    [Fact]
    public void ImageLoadFailure_FallsBackToFile()
    {
        var imagePath = Path.Combine(_root, "broken.png");
        File.WriteAllBytes(imagePath, new byte[] { 1 });

        var raw = DropFileClipBuilder.Build(new[] { imagePath }, DateTimeOffset.UtcNow, _ => null);
        var normalized = ClipNormalizer.Normalize(raw!);

        Assert.NotNull(normalized);
        Assert.Equal(ClipType.File, normalized!.Type);
        Assert.Equal("broken.png", normalized.Title);
    }

    [Fact]
    public void Directory_IsKeptAsFileRef()
    {
        var directory = Path.Combine(_root, "folder");
        Directory.CreateDirectory(directory);

        var raw = DropFileClipBuilder.Build(new[] { directory }, DateTimeOffset.UtcNow);
        var normalized = ClipNormalizer.Normalize(raw!);

        Assert.NotNull(normalized);
        Assert.Equal(ClipType.File, normalized!.Type);
        Assert.Single(raw!.Files!);
        Assert.Equal(0, raw.Files![0].Bytes);
    }
}
