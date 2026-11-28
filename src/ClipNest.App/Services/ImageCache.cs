using System.IO;
using System.Windows.Media.Imaging;

namespace ClipNest.App.Services;

/// <summary>
/// 按“路径 + 解码宽度”缓存已冻结的位图，避免切换筛选 / 切换视图时重复在 UI 线程解码。
/// 所有位图在缓存前必须已 <see cref="BitmapSource.Freeze"/>，可安全跨线程复用。
/// </summary>
public sealed class ImageCache
{
    /// <summary>列表缩略图解码宽度（网格卡片约 300 DIP，留 1x 余量）。</summary>
    public const int ThumbnailWidth = 320;

    /// <summary>预览区大图解码宽度（预览区最宽约 310 DIP，按 2x 屏留余量）。</summary>
    public const int PreviewWidth = 700;

    /// <summary>后台预热时最多解码多少张，避免大列表一次把整个库解进内存。</summary>
    public const int MaxPreloadItems = 60;

    public static ImageCache Thumbnails { get; } = new(32L * 1024 * 1024);

    public static ImageCache Previews { get; } = new(16L * 1024 * 1024);

    private sealed class Entry
    {
        public required string Key { get; init; }
        public required BitmapSource Bitmap { get; init; }
        public required long Bytes { get; init; }
    }

    private readonly object _gate = new();
    private readonly Dictionary<string, LinkedListNode<Entry>> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly LinkedList<Entry> _order = new();
    private readonly long _budgetBytes;
    private long _bytes;

    public ImageCache(long budgetBytes) => _budgetBytes = Math.Max(0, budgetBytes);

    public BitmapSource? TryGet(string path, int decodeWidth)
    {
        var key = KeyFor(path, decodeWidth);
        lock (_gate)
        {
            if (!_entries.TryGetValue(key, out var node)) return null;

            _order.Remove(node);
            _order.AddFirst(node);
            return node.Value.Bitmap;
        }
    }

    /// <summary>命中缓存直接返回；未命中时在当前线程解码并写入缓存。</summary>
    public BitmapSource? GetOrAdd(string path, int decodeWidth)
    {
        var cached = TryGet(path, decodeWidth);
        if (cached is not null) return cached;

        var bitmap = Decode(path, decodeWidth);
        if (bitmap is not null) Add(path, decodeWidth, bitmap);
        return bitmap;
    }

    public void Add(string path, int decodeWidth, BitmapSource bitmap)
    {
        var bytes = (long)bitmap.PixelWidth * bitmap.PixelHeight * 4;
        if (bytes <= 0 || bytes > _budgetBytes) return;

        var key = KeyFor(path, decodeWidth);
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var existing))
            {
                _order.Remove(existing);
                _entries.Remove(key);
                _bytes -= existing.Value.Bytes;
            }

            var node = _order.AddFirst(new Entry { Key = key, Bitmap = bitmap, Bytes = bytes });
            _entries[key] = node;
            _bytes += bytes;

            while (_bytes > _budgetBytes && _order.Last is { } last)
            {
                _order.RemoveLast();
                _entries.Remove(last.Value.Key);
                _bytes -= last.Value.Bytes;
            }
        }
    }

    /// <summary>在后台线程预解码，供后续绑定直接命中缓存；列表重新加载后调用。</summary>
    public void Preload(IEnumerable<string> paths, int decodeWidth, CancellationToken cancellationToken)
    {
        var pending = paths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxPreloadItems)
            .ToList();
        if (pending.Count == 0) return;

        _ = Task.Run(() =>
        {
            foreach (var path in pending)
            {
                if (cancellationToken.IsCancellationRequested) return;

                try
                {
                    if (TryGet(path, decodeWidth) is not null) continue;

                    var bitmap = Decode(path, decodeWidth);
                    if (bitmap is not null) Add(path, decodeWidth, bitmap);
                }
                catch (Exception)
                {
                    // 单张解码失败不影响其余预热
                }
            }
        }, CancellationToken.None);
    }

    /// <summary>解码并冻结位图，可在任意线程调用。</summary>
    public static BitmapSource? Decode(string path, int decodeWidth)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;

        try
        {
            if (!File.Exists(path)) return null;

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            if (decodeWidth > 0) image.DecodePixelWidth = decodeWidth;
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }

    private static string KeyFor(string path, int decodeWidth) => $"{decodeWidth}|{path}";
}
