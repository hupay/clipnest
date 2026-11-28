using ClipNest.Core.Models;

namespace ClipNest.Core.Services;

/// <summary>
/// 把剪贴板原始内容规范化为可入库的模型。纯逻辑，不依赖 WPF 或数据库。
/// 优先级：单张图片文件 &gt; 图片 &gt; 文件列表 &gt; 文本/链接。
/// 短文本 + 图片（如浏览器复制图片带的 URL）优先图片；
/// 长文本 + 图片（如 Office 表格同时带位图）优先文本，避免把表格存成截图。
/// </summary>
public static class ClipNormalizer
{
    public static NormalizedClip? Normalize(RawClip raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        var capturedAt = raw.CapturedAt == default ? DateTimeOffset.UtcNow : raw.CapturedAt;

        var text = TextNormalizer.Normalize(raw.Text);
        var hasImage = raw.PngBytes is { Length: > 0 };
        var singleImageFile = raw.Files is { Count: 1 } && ImageFile.IsImagePath(raw.Files[0].Path);
        var singleVideoFile = raw.Files is { Count: 1 } && VideoFile.IsVideoPath(raw.Files[0].Path);
        var hasShortText = !string.IsNullOrWhiteSpace(text) && text.Length <= 120 && !text.Contains('\n');
        var noFiles = raw.Files is null || raw.Files.Count == 0;

        var preferImage = hasImage
            && (noFiles || singleImageFile)
            && (singleImageFile || string.IsNullOrWhiteSpace(text) || hasShortText);

        if (preferImage)
            return CreateImage(raw, singleImageFile ? raw.Files : null, capturedAt);

        if (singleVideoFile)
            return CreateVideo(raw, raw.Files![0], capturedAt);

        if (raw.Files is { Count: > 0 })
        {
            var files = raw.Files
                .Where(file => !string.IsNullOrWhiteSpace(file.Path))
                .ToList();

            if (files.Count > 0)
            {
                var totalBytes = files.Sum(file => file.Bytes);
                var title = files.Count == 1
                    ? Path.GetFileName(files[0].Path)
                    : $"{files.Count} 个文件";
                if (string.IsNullOrWhiteSpace(title)) title = "文件";

                return new NormalizedClip
                {
                    Type = ClipType.File,
                    ContentHash = ContentHasher.ComputeFileSet(files),
                    Title = title,
                    TextContent = string.Join('\n', files.Select(file => file.Path)),
                    MetaJson = ClipMetadata.ToJson(new ClipMetadata
                    {
                        Bytes = totalBytes,
                        Files = files
                    }),
                    SizeLabel = ByteSize.Format(totalBytes),
                    SourceApp = raw.SourceApp,
                    SourceTitle = raw.SourceTitle,
                    CapturedAt = capturedAt
                };
            }
        }

        if (!string.IsNullOrWhiteSpace(text))
        {
            if (UrlClassifier.TryGetHttpUri(text, out var uri) && uri is not null)
            {
                return new NormalizedClip
                {
                    Type = ClipType.Link,
                    ContentHash = ContentHasher.ComputeText(text),
                    Title = Trim(uri.Host + uri.AbsolutePath, 96),
                    TextContent = text,
                    MetaJson = ClipMetadata.ToJson(new ClipMetadata { Domain = uri.Host }),
                    SizeLabel = uri.Host,
                    SourceApp = raw.SourceApp,
                    SourceTitle = raw.SourceTitle,
                    CapturedAt = capturedAt
                };
            }

            return new NormalizedClip
            {
                Type = ClipType.Text,
                ContentHash = ContentHasher.ComputeText(text),
                Title = MakeTextTitle(text),
                TextContent = text,
                MetaJson = "{}",
                SizeLabel = $"{text.Length} 字",
                SourceApp = raw.SourceApp,
                SourceTitle = raw.SourceTitle,
                CapturedAt = capturedAt
            };
        }

        return hasImage ? CreateImage(raw, null, capturedAt) : null;
    }

    private static NormalizedClip CreateImage(
        RawClip raw,
        IReadOnlyList<ClipFileRef>? files,
        DateTimeOffset capturedAt)
    {
        var png = raw.PngBytes!;
        var width = raw.ImageWidth;
        var height = raw.ImageHeight;
        var hasDimensions = width is > 0 && height is > 0;
        var fileName = files is { Count: > 0 } ? Path.GetFileName(files[0].Path) : null;

        var title = !string.IsNullOrWhiteSpace(fileName)
            ? fileName
            : hasDimensions ? $"图片 {width}×{height}" : "图片";

        return new NormalizedClip
        {
            Type = ClipType.Image,
            ContentHash = ContentHasher.Compute(png),
            Title = title,
            MetaJson = ClipMetadata.ToJson(new ClipMetadata
            {
                Width = width,
                Height = height,
                Bytes = png.Length,
                Files = files?.ToList()
            }),
            SizeLabel = hasDimensions ? $"{width}×{height}" : ByteSize.Format(png.Length),
            ImagePng = png,
            Thumbnail = raw.Thumbnail,
            ImageWidth = width,
            ImageHeight = height,
            SourceApp = raw.SourceApp,
            SourceTitle = raw.SourceTitle,
            CapturedAt = capturedAt
        };
    }

    private static NormalizedClip CreateVideo(
        RawClip raw,
        ClipFileRef file,
        DateTimeOffset capturedAt)
    {
        var png = raw.PngBytes;
        var hasCover = png is { Length: > 0 };
        var width = raw.ImageWidth ?? 0;
        var height = raw.ImageHeight ?? 0;
        var durationMs = raw.VideoDurationMs;
        var duration = durationMs is > 0
            ? TimeSpan.FromMilliseconds(durationMs.Value)
            : TimeSpan.Zero;

        var title = Path.GetFileName(file.Path);
        if (string.IsNullOrWhiteSpace(title)) title = "视频";

        return new NormalizedClip
        {
            Type = ClipType.Video,
            ContentHash = hasCover
                ? ContentHasher.Compute(png!)
                : ContentHasher.ComputeFileSet(new[] { file }),
            Title = title,
            TextContent = file.Path,
            MetaJson = ClipMetadata.ToJson(new ClipMetadata
            {
                Width = width,
                Height = height,
                Bytes = file.Bytes,
                DurationMs = durationMs,
                Files = new List<ClipFileRef> { file }
            }),
            SizeLabel = duration > TimeSpan.Zero
                ? $"{(int)duration.TotalMinutes:00}:{duration.Seconds:00}"
                : ByteSize.Format(file.Bytes),
            ImagePng = png,
            Thumbnail = raw.Thumbnail,
            ImageWidth = width,
            ImageHeight = height,
            SourceApp = raw.SourceApp,
            SourceTitle = raw.SourceTitle,
            CapturedAt = capturedAt
        };
    }

    private static string MakeTextTitle(string text)
    {
        var firstLine = text.Split('\n', 2)[0].Trim();
        if (string.IsNullOrWhiteSpace(firstLine)) firstLine = "文本片段";
        return Trim(firstLine, 80);
    }

    private static string Trim(string value, int maxLength)
    {
        value = value.Trim();
        return value.Length <= maxLength ? value : value[..(maxLength - 1)] + "…";
    }
}
