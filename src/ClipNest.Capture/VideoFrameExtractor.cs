using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClipNest.Capture;

public sealed record VideoFramePayload(byte[] Png, byte[]? Thumbnail, int Width, int Height, long DurationMs);

/// <summary>
/// 用 WPF MediaPlayer 在视频约第 1 秒处渲染一帧，作为封面。
/// 必须在有 Dispatcher 的 UI 线程上调用（拖入窗口时就是 UI 线程）。
/// </summary>
public static class VideoFrameExtractor
{
    public static async Task<VideoFramePayload?> ExtractAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        if (!File.Exists(path)) return null;

        var player = new MediaPlayer { ScrubbingEnabled = true, Volume = 0 };
        var opened = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

        player.MediaOpened += (_, _) => opened.TrySetResult(true);
        player.MediaFailed += (_, e) => opened.TrySetException(
            e.ErrorException ?? new InvalidOperationException("视频打开失败"));

        try
        {
            player.Open(new Uri(path, UriKind.Absolute));

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            using var registration = linked.Token.Register(() => opened.TrySetCanceled());
            await opened.Task.ConfigureAwait(true);

            var width = player.NaturalVideoWidth;
            var height = player.NaturalVideoHeight;
            if (width <= 0 || height <= 0) return null;

            var duration = player.NaturalDuration.HasTimeSpan
                ? player.NaturalDuration.TimeSpan
                : TimeSpan.Zero;
            var position = duration > TimeSpan.FromSeconds(2)
                ? TimeSpan.FromSeconds(1)
                : TimeSpan.Zero;

            player.Position = position;
            player.Play();
            await Task.Delay(300, cancellationToken).ConfigureAwait(true);
            player.Pause();

            var scale = Math.Min(1.0, 1600.0 / Math.Max(width, height));
            var pixelWidth = Math.Max(1, (int)(width * scale));
            var pixelHeight = Math.Max(1, (int)(height * scale));

            var drawing = new VideoDrawing { Player = player, Rect = new Rect(0, 0, pixelWidth, pixelHeight) };
            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen()) context.DrawDrawing(drawing);

            var bitmap = new RenderTargetBitmap(pixelWidth, pixelHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();

            return new VideoFramePayload(
                ImageEncoder.EncodePng(bitmap),
                ImageEncoder.CreateThumbnail(bitmap),
                width,
                height,
                (long)duration.TotalMilliseconds);
        }
        catch
        {
            return null;
        }
        finally
        {
            player.Close();
        }
    }
}
