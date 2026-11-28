using ClipNest.Core.Models;
using ClipNest.Core.Services;

namespace ClipNest.Tests;

public sealed class ClipNormalizerTests
{
    private static readonly DateTimeOffset CapturedAt = new(2026, 11, 26, 9, 41, 0, TimeSpan.Zero);

    [Fact]
    public void Text_IsNormalized_AndHashed()
    {
        var clip = ClipNormalizer.Normalize(new RawClip
        {
            Text = "hello\r\nworld\r\n",
            CapturedAt = CapturedAt
        });

        Assert.NotNull(clip);
        Assert.Equal(ClipType.Text, clip!.Type);
        Assert.Equal("hello\nworld", clip.TextContent);
        Assert.Equal(ContentHasher.ComputeText("hello\nworld"), clip.ContentHash);
        Assert.Equal("hello", clip.Title);
    }

    [Fact]
    public void Url_BecomesLink_WithDomainMetadata()
    {
        var clip = ClipNormalizer.Normalize(new RawClip
        {
            Text = "https://tailwindcss.com/blog/tailwindcss-v4",
            CapturedAt = CapturedAt
        });

        Assert.NotNull(clip);
        Assert.Equal(ClipType.Link, clip!.Type);
        Assert.Equal("https://tailwindcss.com/blog/tailwindcss-v4", clip.TextContent);

        var metadata = ClipMetadata.FromJson(clip.MetaJson);
        Assert.NotNull(metadata);
        Assert.Equal("tailwindcss.com", metadata!.Domain);
    }

    [Fact]
    public void LongText_WinsOverImage_WhenBothPresent()
    {
        var longText = string.Join("\n", Enumerable.Repeat("表格数据", 30));
        var clip = ClipNormalizer.Normalize(new RawClip
        {
            Text = longText,
            PngBytes = new byte[] { 1, 2, 3 },
            ImageWidth = 100,
            ImageHeight = 50,
            CapturedAt = CapturedAt
        });

        Assert.NotNull(clip);
        Assert.Equal(ClipType.Text, clip!.Type);
    }

    [Fact]
    public void ShortText_WithImage_PrefersImage()
    {
        var clip = ClipNormalizer.Normalize(new RawClip
        {
            Text = "https://example.com/a.png",
            PngBytes = new byte[] { 1, 2, 3 },
            ImageWidth = 100,
            ImageHeight = 50,
            CapturedAt = CapturedAt
        });

        Assert.NotNull(clip);
        Assert.Equal(ClipType.Image, clip!.Type);
    }

    [Fact]
    public void SingleVideoFile_BecomesVideo()
    {
        var file = new ClipFileRef { Path = "C:\\clip.mp4", Bytes = 1000, ModifiedUnixMs = 123 };
        var clip = ClipNormalizer.Normalize(new RawClip
        {
            Files = new[] { file },
            VideoDurationMs = 5000,
            CapturedAt = CapturedAt
        });

        Assert.NotNull(clip);
        Assert.Equal(ClipType.Video, clip!.Type);
        Assert.Equal("clip.mp4", clip.Title);
        Assert.Equal("00:05", clip.SizeLabel);

        var metadata = ClipMetadata.FromJson(clip.MetaJson);
        Assert.NotNull(metadata);
        Assert.Equal(5000, metadata!.DurationMs);
    }

    [Fact]
    public void SingleVideoFile_WithCover_KeepsCover()
    {
        var file = new ClipFileRef { Path = "C:\\clip.mp4", Bytes = 1000, ModifiedUnixMs = 123 };
        var cover = new byte[] { 1, 2, 3, 4 };
        var clip = ClipNormalizer.Normalize(new RawClip
        {
            Files = new[] { file },
            PngBytes = cover,
            Thumbnail = cover,
            ImageWidth = 1920,
            ImageHeight = 1080,
            VideoDurationMs = 5000,
            CapturedAt = CapturedAt
        });

        Assert.NotNull(clip);
        Assert.Equal(ClipType.Video, clip!.Type);
        Assert.Equal(cover, clip.ImagePng);
        Assert.Equal(ContentHasher.Compute(cover), clip.ContentHash);
    }

    [Fact]
    public void SingleImageFile_BecomesImage()
    {
        var file = new ClipFileRef { Path = "C:\\pic.jpg", Bytes = 100, ModifiedUnixMs = 123 };
        var clip = ClipNormalizer.Normalize(new RawClip
        {
            Files = new[] { file },
            PngBytes = new byte[] { 1, 2, 3 },
            ImageWidth = 100,
            ImageHeight = 50,
            CapturedAt = CapturedAt
        });

        Assert.NotNull(clip);
        Assert.Equal(ClipType.Image, clip!.Type);
        Assert.Equal("pic.jpg", clip.Title);

        var metadata = ClipMetadata.FromJson(clip.MetaJson);
        Assert.NotNull(metadata);
        Assert.Single(metadata!.Files!);
        Assert.Equal("pic.jpg", metadata.Files![0].Name);
    }

    [Fact]
    public void SingleImageFile_WithoutImageBytes_StaysFile()
    {
        var file = new ClipFileRef { Path = "C:\\pic.jpg", Bytes = 100, ModifiedUnixMs = 123 };
        var clip = ClipNormalizer.Normalize(new RawClip
        {
            Files = new[] { file },
            CapturedAt = CapturedAt
        });

        Assert.NotNull(clip);
        Assert.Equal(ClipType.File, clip!.Type);
    }

    [Fact]
    public void Image_IsUsed_WhenNoText()
    {
        var bytes = new byte[] { 1, 2, 3, 4 };
        var clip = ClipNormalizer.Normalize(new RawClip
        {
            PngBytes = bytes,
            ImageWidth = 100,
            ImageHeight = 50,
            CapturedAt = CapturedAt
        });

        Assert.NotNull(clip);
        Assert.Equal(ClipType.Image, clip!.Type);
        Assert.Equal("图片 100×50", clip.Title);
        Assert.Equal(ContentHasher.Compute(bytes), clip.ContentHash);
        Assert.Equal(bytes, clip.ImagePng);
    }

    [Fact]
    public void FileList_BecomesFile_AndHashIsOrderIndependent()
    {
        var a = new ClipFileRef { Path = "C:\\a.txt", Bytes = 10, ModifiedUnixMs = 1000 };
        var b = new ClipFileRef { Path = "C:\\b.txt", Bytes = 20, ModifiedUnixMs = 2000 };

        var first = ClipNormalizer.Normalize(new RawClip
        {
            Files = new[] { a, b },
            CapturedAt = CapturedAt
        });
        var second = ClipNormalizer.Normalize(new RawClip
        {
            Files = new[] { b, a },
            CapturedAt = CapturedAt
        });

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.Equal(ClipType.File, first!.Type);
        Assert.Equal("2 个文件", first.Title);
        Assert.Equal(first.ContentHash, second!.ContentHash);
    }

    [Fact]
    public void EmptyClip_ReturnsNull()
    {
        Assert.Null(ClipNormalizer.Normalize(new RawClip { Text = "  \r\n  ", CapturedAt = CapturedAt }));
    }

    [Fact]
    public void Metadata_RoundTrips()
    {
        var metadata = new ClipMetadata
        {
            Width = 1920,
            Height = 1080,
            Bytes = 412000,
            Domain = "example.com",
            Files = new List<ClipFileRef>
            {
                new() { Path = "C:\\a.pdf", Bytes = 100, ModifiedUnixMs = 123 }
            }
        };

        var json = ClipMetadata.ToJson(metadata);
        var parsed = ClipMetadata.FromJson(json);

        Assert.NotNull(parsed);
        Assert.Equal(1920, parsed!.Width);
        Assert.Equal(1080, parsed.Height);
        Assert.Equal("example.com", parsed.Domain);
        Assert.Single(parsed.Files!);
        Assert.Equal("a.pdf", parsed.Files![0].Name);
    }
}
