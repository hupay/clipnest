namespace ClipNest.App.Services;

/// <summary>Mutex 保证单实例，命名事件负责让第二个实例唤醒第一个。</summary>
public sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _showEvent;
    private readonly RegisteredWaitHandle? _wait;
    private bool _disposed;

    public bool IsFirstInstance { get; }

    public event EventHandler? ShowRequested;

    public SingleInstance(string name = "ClipNest")
    {
        _mutex = new Mutex(initiallyOwned: true, $@"Local\{name}.Mutex", out var createdNew);
        IsFirstInstance = createdNew;
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\{name}.Show");

        if (createdNew)
        {
            _wait = ThreadPool.RegisterWaitForSingleObject(
                _showEvent,
                (_, _) => ShowRequested?.Invoke(this, EventArgs.Empty),
                state: null,
                millisecondsTimeOutInterval: Timeout.Infinite,
                executeOnlyOnce: false);
        }
    }

    public void SignalShow() => _showEvent.Set();

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _wait?.Unregister(null);

        if (IsFirstInstance)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // 未持有互斥量时忽略
            }
        }

        _mutex.Dispose();
        _showEvent.Dispose();
    }
}
