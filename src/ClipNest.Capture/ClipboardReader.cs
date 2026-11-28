using System.Collections.Specialized;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media.Imaging;
using ClipNest.Core.Models;

namespace ClipNest.Capture;

/// <summary>
/// 读取剪贴板。必须在 STA 线程调用；调用方负责把结果交给后台管线处理。
/// </summary>
public sealed class ClipboardReader
{
    private const int MaxAttempts = 5;
    private const int RetryDelayMs = 20;

    public bool TryRead(out ClipboardSnapshot? snapshot)
    {
        snapshot = null;

        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            try
            {
                return TryReadCore(out snapshot);
            }
            catch (ExternalException)
            {
                // 剪贴板被其他程序短暂占用，退避后重试
                Thread.Sleep(RetryDelayMs);
            }
        }

        return false;
    }

    private static bool TryReadCore(out ClipboardSnapshot? snapshot)
    {
        snapshot = null;

        var data = Clipboard.GetDataObject();
        if (data is null) return false;

        // 自己写回剪贴板的内容不采集，避免「复制 → 再入库」的回环
        if (data.GetDataPresent(ClipboardFormats.SelfMarker)) return false;

        string? text = null;
        if (data.GetDataPresent(DataFormats.UnicodeText))
            text = data.GetData(DataFormats.UnicodeText) as string;
        if (string.IsNullOrEmpty(text) && data.GetDataPresent(DataFormats.Text))
            text = data.GetData(DataFormats.Text) as string;

        string? html = null;
        if (data.GetDataPresent(DataFormats.Html))
            html = ReadHtml(data.GetData(DataFormats.Html));

        IReadOnlyList<string>? files = null;
        if (data.GetDataPresent(DataFormats.FileDrop))
        {
            var dropped = data.GetData(DataFormats.FileDrop);
            if (dropped is string[] array)
                files = array.Where(Exists).ToArray();
            else if (dropped is StringCollection collection)
                files = collection.Cast<string>().Where(Exists).ToArray();
        }

        BitmapSource? image = null;
        if (files is { Count: 1 } && ImageFile.IsImagePath(files[0]))
        {
            // 从资源管理器 / QQ 复制的图片文件：直接按图片读取，便于预览
            image = TryLoadImage(files[0]);
        }
        else if ((files?.Count ?? 0) == 0)
        {
            if (data.GetDataPresent(DataFormats.Bitmap) &&
                data.GetData(DataFormats.Bitmap) is BitmapSource bitmap)
            {
                if (bitmap.CanFreeze) bitmap.Freeze();
                image = bitmap;
            }
            else
            {
                try
                {
                    var fallback = Clipboard.GetImage();
                    if (fallback is not null)
                    {
                        if (fallback.CanFreeze) fallback.Freeze();
                        image = fallback;
                    }
                }
                catch (ExternalException)
                {
                    // 没有图片格式时忽略
                }
            }
        }

        if (text is null && html is null && image is null && (files?.Count ?? 0) == 0)
            return false;

        var (sourceApp, sourceTitle) = ForegroundWindow.Get();

        snapshot = new ClipboardSnapshot
        {
            Text = text,
            Html = html,
            Image = image,
            FilePaths = files,
            SourceApp = sourceApp,
            SourceTitle = sourceTitle,
            CapturedAt = DateTimeOffset.UtcNow
        };

        return snapshot.HasContent;
    }

    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    private static BitmapSource? TryLoadImage(string path)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.EndInit();
            if (image.CanFreeze) image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    private static string? ReadHtml(object? value) => value switch
    {
        string stringValue => stringValue,
        MemoryStream stream => Encoding.UTF8.GetString(stream.ToArray()),
        byte[] bytes => Encoding.UTF8.GetString(bytes),
        _ => null
    };
}
