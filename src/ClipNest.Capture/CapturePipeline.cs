using System.IO;
using System.Threading.Channels;
using ClipNest.Core.Models;
using ClipNest.Core.Services;

namespace ClipNest.Capture;

/// <summary>
/// 采集管线：剪贴板事件 → 有界队列 → 后台规范化/哈希/入库。
/// 事件线程只做快照，编码与写库都在后台完成，避免阻塞剪贴板消息。
/// </summary>
public sealed class CapturePipeline : IAsyncDisposable
{
    private readonly ClipboardListener _listener;
    private readonly ClipIngestionService _ingestion;
    private readonly Channel<ClipboardSnapshot> _channel;
    private readonly CancellationTokenSource _cts = new();
    private Task? _worker;

    public CapturePipeline(ClipIngestionService ingestion)
    {
        _ingestion = ingestion;
        _listener = new ClipboardListener(new ClipboardReader());
        _listener.ClipboardChanged += OnClipboardChanged;
        _listener.Failed += (_, exception) => Error?.Invoke(this, exception);

        _channel = Channel.CreateBounded<ClipboardSnapshot>(new BoundedChannelOptions(64)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
            SingleWriter = false
        });
    }

    public event EventHandler<IngestResult>? ItemIngested;
    public event EventHandler<Exception>? Error;

    /// <summary>剪贴板监听完成注册后完成。</summary>
    public Task Ready => _listener.Ready;

    public bool IsPaused
    {
        get => _listener.IsPaused;
        set => _listener.IsPaused = value;
    }

    public bool IsRealtime { get; private set; }

    public bool TogglePause()
    {
        IsPaused = !IsPaused;
        return IsPaused;
    }

    public void Start(bool realtime = true)
    {
        if (_worker is not null) return;

        IsRealtime = realtime;
        _worker = Task.Run(() => ProcessAsync(_cts.Token));
        if (realtime) _listener.Start();
    }

    /// <summary>切换实时监听；关闭后仍可用 CaptureNow 手动入库。</summary>
    public void SetRealtime(bool enabled)
    {
        if (_worker is null || IsRealtime == enabled) return;

        IsRealtime = enabled;
        if (enabled) _listener.Start();
        else _listener.Stop();
    }

    /// <summary>手动捕获当前剪贴板。</summary>
    public bool CaptureNow() => _listener.CaptureNow();

    private void OnClipboardChanged(object? sender, ClipboardSnapshot snapshot) =>
        _channel.Writer.TryWrite(snapshot);

    private async Task ProcessAsync(CancellationToken cancellationToken)
    {
        try
        {
            await foreach (var snapshot in _channel.Reader.ReadAllAsync(cancellationToken))
            {
                try
                {
                    var normalized = ClipNormalizer.Normalize(ToRawClip(snapshot));
                    if (normalized is null) continue;

                    var result = await _ingestion
                        .IngestAsync(normalized, cancellationToken)
                        .ConfigureAwait(false);

                    ItemIngested?.Invoke(this, result);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception exception)
                {
                    Error?.Invoke(this, exception);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // 正常退出
        }
    }

    private static RawClip ToRawClip(ClipboardSnapshot snapshot)
    {
        byte[]? png = null;
        byte[]? thumbnail = null;
        int? width = null;
        int? height = null;

        var text = TextNormalizer.Normalize(snapshot.Text);
        var hasText = !string.IsNullOrWhiteSpace(text);
        var singleImageFile = snapshot.FilePaths is { Count: 1 } && ImageFile.IsImagePath(snapshot.FilePaths[0]);
        var hasShortText = hasText && text.Length <= 120 && !text.Contains('\n');

        // 单张图片文件、无文本或短文本（如浏览器图片 URL）时优先图片；
        // 长文本（如 Office 表格）不做图片编码，避免把表格存成截图。
        var preferImage = snapshot.Image is not null
            && (singleImageFile || !hasText || hasShortText);

        if (preferImage && snapshot.Image is not null)
        {
            width = snapshot.Image.PixelWidth;
            height = snapshot.Image.PixelHeight;
            png = ImageEncoder.EncodePng(snapshot.Image);
            thumbnail = ImageEncoder.CreateThumbnail(snapshot.Image);
        }

        List<ClipFileRef>? files = null;
        if (snapshot.FilePaths is { Count: > 0 })
        {
            files = new List<ClipFileRef>(snapshot.FilePaths.Count);
            foreach (var path in snapshot.FilePaths)
            {
                long bytes = 0;
                long modified = 0;

                try
                {
                    if (File.Exists(path))
                    {
                        var info = new FileInfo(path);
                        bytes = info.Length;
                        modified = new DateTimeOffset(info.LastWriteTimeUtc).ToUnixTimeMilliseconds();
                    }
                }
                catch
                {
                    // 读取文件元数据失败时以 0 处理，不影响入库
                }

                files.Add(new ClipFileRef
                {
                    Path = path,
                    Bytes = bytes,
                    ModifiedUnixMs = modified
                });
            }
        }

        return new RawClip
        {
            Text = snapshot.Text,
            Html = snapshot.Html,
            PngBytes = png,
            Thumbnail = thumbnail,
            ImageWidth = width,
            ImageHeight = height,
            Files = files,
            SourceApp = snapshot.SourceApp,
            SourceTitle = snapshot.SourceTitle,
            CapturedAt = snapshot.CapturedAt
        };
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        _channel.Writer.TryComplete();
        _listener.Dispose();

        if (_worker is not null)
        {
            try
            {
                await _worker.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // 正常退出
            }
        }

        _cts.Dispose();
    }
}
