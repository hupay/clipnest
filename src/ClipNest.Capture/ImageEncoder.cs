using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ClipNest.Capture;

public static class ImageEncoder
{
    public static byte[] EncodePng(BitmapSource source)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));

        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>生成最长边不超过 maxEdge 的 JPEG 缩略图；体积和解码耗时都远低于 PNG。</summary>
    public static byte[]? CreateThumbnail(BitmapSource source, int maxEdge = 320, int quality = 85)
    {
        try
        {
            var longestEdge = Math.Max(source.PixelWidth, source.PixelHeight);
            BitmapSource target = source;

            if (longestEdge > maxEdge)
            {
                var scale = (double)maxEdge / longestEdge;
                var transformed = new TransformedBitmap(source, new ScaleTransform(scale, scale));
                if (transformed.CanFreeze) transformed.Freeze();
                target = transformed;
            }

            var encoder = new JpegBitmapEncoder { QualityLevel = Math.Clamp(quality, 1, 100) };
            encoder.Frames.Add(BitmapFrame.Create(target));

            using var stream = new MemoryStream();
            encoder.Save(stream);
            return stream.ToArray();
        }
        catch
        {
            return null;
        }
    }
}
