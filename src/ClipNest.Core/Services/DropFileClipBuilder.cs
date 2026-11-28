using ClipNest.Core.Models;

namespace ClipNest.Core.Services;

/// <summary>
/// 把拖入的文件路径构造成 RawClip：单张图片读取为图片（可预览/OCR），
/// 单个视频提取封面帧，多文件或目录按文件列表入库。来源记为「拖入」。
/// </summary>
public static class DropFileClipBuilder
{
    public const string SourceApp = "拖入";

    public static RawClip? Build(
        IEnumerable<string> paths,
        DateTimeOffset capturedAt,
        Func<string, DropImagePayload?>? imageLoader = null)
    {
        var files = CollectFiles(paths);
        if (files.Count == 0) return null;

        byte[]? png = null;
        byte[]? thumbnail = null;
        var width = 0;
        var height = 0;

        if (files.Count == 1 && imageLoader is not null && ImageFile.IsImagePath(files[0].Path))
        {
            var image = imageLoader(files[0].Path);
            if (image is not null)
            {
                png = image.Png;
                thumbnail = image.Thumbnail;
                width = image.Width;
                height = image.Height;
            }
        }

        return CreateRaw(files, png, thumbnail, width, height, null, capturedAt);
    }

    public static async Task<RawClip?> BuildAsync(
        IEnumerable<string> paths,
        DateTimeOffset capturedAt,
        Func<string, Task<DropImagePayload?>>? imageLoader = null,
        Func<string, Task<DropImagePayload?>>? videoLoader = null,
        CancellationToken cancellationToken = default)
    {
        var files = CollectFiles(paths);
        if (files.Count == 0) return null;

        byte[]? png = null;
        byte[]? thumbnail = null;
        var width = 0;
        var height = 0;
        long? durationMs = null;

        if (files.Count == 1)
        {
            var path = files[0].Path;

            if (ImageFile.IsImagePath(path) && imageLoader is not null)
            {
                var image = await imageLoader(path).ConfigureAwait(true);
                if (image is not null)
                {
                    png = image.Png;
                    thumbnail = image.Thumbnail;
                    width = image.Width;
                    height = image.Height;
                }
            }
            else if (VideoFile.IsVideoPath(path) && videoLoader is not null)
            {
                var video = await videoLoader(path).ConfigureAwait(true);
                if (video is not null)
                {
                    png = video.Png;
                    thumbnail = video.Thumbnail;
                    width = video.Width;
                    height = video.Height;
                    durationMs = video.DurationMs > 0 ? video.DurationMs : null;
                }
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return CreateRaw(files, png, thumbnail, width, height, durationMs, capturedAt);
    }

    private static RawClip CreateRaw(
        List<ClipFileRef> files,
        byte[]? png,
        byte[]? thumbnail,
        int width,
        int height,
        long? durationMs,
        DateTimeOffset capturedAt) => new()
    {
        Files = files,
        PngBytes = png,
        Thumbnail = thumbnail,
        ImageWidth = width,
        ImageHeight = height,
        VideoDurationMs = durationMs,
        SourceApp = SourceApp,
        CapturedAt = capturedAt
    };

    private static List<ClipFileRef> CollectFiles(IEnumerable<string> paths)
    {
        var files = new List<ClipFileRef>();
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path)) continue;

            if (File.Exists(path))
            {
                var info = new FileInfo(path);
                files.Add(new ClipFileRef
                {
                    Path = info.FullName,
                    Bytes = info.Length,
                    ModifiedUnixMs = new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds()
                });
            }
            else if (Directory.Exists(path))
            {
                var info = new DirectoryInfo(path);
                files.Add(new ClipFileRef
                {
                    Path = info.FullName,
                    Bytes = 0,
                    ModifiedUnixMs = new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds()
                });
            }
        }

        return files;
    }
}

public sealed record DropImagePayload(byte[] Png, byte[]? Thumbnail, int Width, int Height, long DurationMs = 0);
