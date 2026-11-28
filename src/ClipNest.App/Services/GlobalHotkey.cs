using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace ClipNest.App.Services;

/// <summary>Ctrl+Alt+Space 全局热键，用于显示/隐藏主窗口。</summary>
public sealed class GlobalHotkey : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModNoRepeat = 0x4000;
    private const uint VirtualKeySpace = 0x20;
    private const int HotkeyId = 0x4E53;

    private HwndSource? _source;
    private IntPtr _handle;
    private bool _registered;
    private bool _disposed;
    private readonly int _id;
    private readonly uint _modifiers;
    private readonly uint _virtualKey;

    public GlobalHotkey(
        int id = HotkeyId,
        uint modifiers = ModControl | ModAlt,
        uint virtualKey = VirtualKeySpace)
    {
        _id = id;
        _modifiers = modifiers | ModNoRepeat;
        _virtualKey = virtualKey;
    }

    public event EventHandler? Pressed;

    public bool Register(Window window)
    {
        _handle = new WindowInteropHelper(window).Handle;
        if (_handle == IntPtr.Zero) return false;

        _source = HwndSource.FromHwnd(_handle);
        if (_source is null) return false;

        _source.AddHook(Hook);
        _registered = RegisterHotKey(_handle, _id, _modifiers, _virtualKey);
        return _registered;
    }

    private IntPtr Hook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmHotkey && wParam.ToInt32() == _id)
        {
            Pressed?.Invoke(this, EventArgs.Empty);
            handled = true;
        }

        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_source is not null)
        {
            _source.RemoveHook(Hook);
            _source = null;
        }

        if (_registered)
        {
            UnregisterHotKey(_handle, _id);
            _registered = false;
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
