using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ClipNest.Capture;

/// <summary>
/// 在独立 STA 线程上创建消息窗口，监听 WM_CLIPBOARDUPDATE。
/// 事件驱动、零轮询；150ms 去抖合并连续写入。
/// </summary>
public sealed class ClipboardListener : IDisposable
{
    private const int WmClipboardUpdate = 0x031D;

    private readonly ClipboardReader _reader;
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Thread? _thread;
    private HwndSource? _source;
    private DispatcherTimer? _debounce;
    private volatile bool _paused;
    private volatile bool _disposed;

    public ClipboardListener(ClipboardReader reader)
    {
        _reader = reader;
    }

    public event EventHandler<ClipboardSnapshot>? ClipboardChanged;
    public event EventHandler<Exception>? Failed;

    /// <summary>监听窗口完成注册后完成；调用方可在写入剪贴板前等待。</summary>
    public Task Ready => _ready.Task;

    public bool IsPaused
    {
        get => _paused;
        set => _paused = value;
    }

    public void Start()
    {
        if (_disposed || _thread is not null) return;

        _thread = new Thread(Run)
        {
            IsBackground = true,
            Name = "ClipNest.Clipboard"
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
    }

    /// <summary>手动捕获：在临时 STA 线程读一次剪贴板，不依赖后台监听。</summary>
    public bool CaptureNow()
    {
        if (_disposed) return false;

        ClipboardSnapshot? snapshot = null;
        Exception? error = null;

        var thread = new Thread(() =>
        {
            try
            {
                if (_reader.TryRead(out var value)) snapshot = value;
            }
            catch (Exception exception)
            {
                error = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (error is not null)
        {
            Failed?.Invoke(this, error);
            return false;
        }

        if (snapshot is null) return false;

        ClipboardChanged?.Invoke(this, snapshot);
        return true;
    }

    /// <summary>停止后台监听，可稍后再次 Start。</summary>
    public void Stop()
    {
        if (_thread is null) return;

        try
        {
            if (_source is not null)
            {
                RemoveClipboardFormatListener(_source.Handle);
                _source.Dispatcher.InvokeShutdown();
            }
        }
        catch
        {
            // 关闭阶段的异常不阻断
        }

        _thread.Join(1500);
        _source?.Dispose();
        _source = null;
        _thread = null;
        _debounce = null;
    }

    private void Run()
    {
        var parameters = new HwndSourceParameters("ClipNest.ClipboardListener")
        {
            Width = 0,
            Height = 0,
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP
            ExtendedWindowStyle = 0x00000080          // WS_EX_TOOLWINDOW，不进入任务栏
        };

        _source = new HwndSource(parameters);
        if (_disposed)
        {
            _ready.TrySetCanceled();
            _source.Dispose();
            return;
        }

        _source.AddHook(WndProc);
        _debounce = new DispatcherTimer(DispatcherPriority.Background, _source.Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(150)
        };
        _debounce.Tick += OnDebounceTick;

        if (!AddClipboardFormatListener(_source.Handle))
        {
            var exception = new InvalidOperationException(
                $"AddClipboardFormatListener 失败，Win32 错误码 {Marshal.GetLastWin32Error()}");
            _ready.TrySetException(exception);
            Failed?.Invoke(this, exception);
        }
        else
        {
            _ready.TrySetResult();
        }

        try
        {
            Dispatcher.Run();
        }
        catch (InvalidOperationException)
        {
            // Dispatcher 已被释放，退出线程
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmClipboardUpdate)
        {
            _debounce?.Stop();
            _debounce?.Start();
            handled = true;
        }

        return IntPtr.Zero;
    }

    private void OnDebounceTick(object? sender, EventArgs e)
    {
        _debounce?.Stop();
        if (_paused || _disposed) return;

        try
        {
            if (_reader.TryRead(out var snapshot) && snapshot is not null)
                ClipboardChanged?.Invoke(this, snapshot);
        }
        catch (Exception exception)
        {
            Failed?.Invoke(this, exception);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _ready.TrySetCanceled();
        Stop();
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool AddClipboardFormatListener(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
}
