using System.Collections.Specialized;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media.Imaging;

namespace ClipNest.Capture;

/// <summary>把内容写回剪贴板，并附带自身标记，避免被监听器再次采集。</summary>
public static class ClipboardWriter
{
    public static void SetText(string text)
    {
        var data = new DataObject();
        data.SetData(DataFormats.UnicodeText, text);
        data.SetData(ClipboardFormats.SelfMarker, "1");
        SetData(data);
    }

    public static void SetImage(byte[] pngBytes)
    {
        using var stream = new MemoryStream(pngBytes);

        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = stream;
        image.EndInit();
        image.Freeze();

        var data = new DataObject();
        data.SetImage(image);
        data.SetData(ClipboardFormats.SelfMarker, "1");
        SetData(data);
    }

    public static void SetFileDrop(IEnumerable<string> paths)
    {
        var collection = new StringCollection();
        collection.AddRange(paths.Where(path => File.Exists(path) || Directory.Exists(path)).ToArray());
        if (collection.Count == 0) return;

        var data = new DataObject();
        data.SetFileDropList(collection);
        data.SetData(ClipboardFormats.SelfMarker, "1");
        SetData(data);
    }

    private static void SetData(DataObject data)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(data, copy: true);
                return;
            }
            catch (ExternalException) when (attempt < 4)
            {
                Thread.Sleep(100);
            }
        }
    }
}
