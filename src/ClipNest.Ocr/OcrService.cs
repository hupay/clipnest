using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Sdcb.SimdPaddleOCR;
using Sdcb.SimdPaddleOCR.Models.ChineseV6Tiny;

namespace ClipNest.Ocr;

public sealed record OcrTextResult(
    string Text,
    int LineCount,
    TimeSpan Duration,
    int Width,
    int Height);

/// <summary>
/// 图片 OCR。Tiny 模型内嵌在程序集里，首次识别时懒加载；
/// 推理串行执行，避免 PaddleOcrAll 并发使用。
/// </summary>
public sealed class OcrService : IDisposable
{
    private const int TargetLongEdge = 1600;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private PaddleOcrAll? _ocr;
    private bool _disposed;

    public async Task<OcrTextResult> RecognizeAsync(
        BitmapSource source,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.CanFreeze && !source.IsFrozen) source.Freeze();

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_disposed) throw new ObjectDisposedException(nameof(OcrService));

            _ocr ??= await PaddleOcrAll.LoadAsync(ChineseV6TinyModels.Default).ConfigureAwait(false);
            var ocr = _ocr;

            return await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();

                var prepared = Prepare(source);
                var stopwatch = Stopwatch.StartNew();
                var result = ocr.Run(
                    prepared.Pixels,
                    prepared.Width,
                    prepared.Height,
                    prepared.Stride,
                    ImagePixelFormat.Bgra32);
                stopwatch.Stop();

                return new OcrTextResult(
                    result.Text,
                    result.Lines.Length,
                    stopwatch.Elapsed,
                    prepared.Width,
                    prepared.Height);
            }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private static PreparedImage Prepare(BitmapSource source)
    {
        BitmapSource bitmap = source;

        var longEdge = Math.Max(source.PixelWidth, source.PixelHeight);
        if (longEdge > 0 && longEdge < TargetLongEdge)
        {
            // 小字截图先放大，提升检测与识别率
            var scale = Math.Min(2.0, (double)TargetLongEdge / longEdge);
            var transformed = new TransformedBitmap(source, new ScaleTransform(scale, scale));
            if (transformed.CanFreeze) transformed.Freeze();
            bitmap = transformed;
        }

        var converted = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
        var width = converted.PixelWidth;
        var height = converted.PixelHeight;
        var stride = width * 4;
        var pixels = new byte[stride * height];
        converted.CopyPixels(pixels, stride, 0);

        return new PreparedImage(pixels, width, height, stride);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        // 退出时可能仍有推理任务在跑；不主动释放共享实例与信号量，
        // 避免 PaddleOcrAll / SemaphoreSlim 在使用中被 Dispose，交给进程回收。
        _ocr = null;
    }

    private readonly record struct PreparedImage(byte[] Pixels, int Width, int Height, int Stride);
}
