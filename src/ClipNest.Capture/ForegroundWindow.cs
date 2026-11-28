using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace ClipNest.Capture;

/// <summary>
/// 捕获时识别前台应用。手动捕获发生在随手存窗口内，此时前台是自身，
/// 因此用 WinEvent 跟踪“最近一个非自身的应用”作为来源。
/// </summary>
public static class ForegroundWindow
{
    private const uint EventSystemForeground = 0x0003;
    private const uint WineventOutOfContext = 0x0000;
    private const uint WineventSkipOwnProcess = 0x0002;

    private delegate void WinEventDelegate(
        IntPtr hook,
        uint eventType,
        IntPtr hwnd,
        int objectId,
        int childId,
        uint threadId,
        uint time);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(
        uint eventMin,
        uint eventMax,
        IntPtr eventHookAssembly,
        WinEventDelegate eventHook,
        uint processId,
        uint threadId,
        uint flags);

    [DllImport("user32.dll")]
    private static extern bool UnhookWinEvent(IntPtr hook);

    private static readonly object Sync = new();
    private static IntPtr _hook;
    private static WinEventDelegate? _callback;
    private static (string? App, string? Title) _lastExternal;

    public static void StartTracking()
    {
        if (_hook != IntPtr.Zero) return;

        _callback = OnForegroundChanged;
        _hook = SetWinEventHook(
            EventSystemForeground,
            EventSystemForeground,
            IntPtr.Zero,
            _callback,
            0,
            0,
            WineventOutOfContext | WineventSkipOwnProcess);
    }

    public static void StopTracking()
    {
        if (_hook != IntPtr.Zero)
        {
            UnhookWinEvent(_hook);
            _hook = IntPtr.Zero;
        }

        _callback = null;
    }

    public static (string? App, string? Title) Get()
    {
        try
        {
            var hwnd = GetForegroundWindow();
            if (hwnd != IntPtr.Zero)
            {
                GetWindowThreadProcessId(hwnd, out var processId);
                if (processId != (uint)Environment.ProcessId)
                    return Describe(hwnd);
            }
        }
        catch
        {
            // 前台窗口可能正在销毁
        }

        lock (Sync)
        {
            if (!string.IsNullOrWhiteSpace(_lastExternal.App))
                return _lastExternal;
        }

        return (null, null);
    }

    private static void OnForegroundChanged(
        IntPtr hook,
        uint eventType,
        IntPtr hwnd,
        int objectId,
        int childId,
        uint threadId,
        uint time)
    {
        if (hwnd == IntPtr.Zero) return;

        var (app, title) = Describe(hwnd);
        if (string.IsNullOrWhiteSpace(app)) return;

        lock (Sync) _lastExternal = (app, title);
    }

    private static (string? App, string? Title) Describe(IntPtr hwnd)
    {
        try
        {
            GetWindowThreadProcessId(hwnd, out var processId);

            var title = new StringBuilder(512);
            GetWindowText(hwnd, title, title.Capacity);

            using var process = Process.GetProcessById((int)processId);
            return (process.ProcessName, title.Length > 0 ? title.ToString() : null);
        }
        catch
        {
            return (null, null);
        }
    }
}
