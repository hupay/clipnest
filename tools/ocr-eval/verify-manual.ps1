$ErrorActionPreference = 'Stop'

try { Add-Type -AssemblyName System.Drawing.Common } catch { Add-Type -AssemblyName System.Drawing }
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

public static class ManualProbe2
{
    [DllImport("user32.dll")]
    public static extern void keybd_event(byte bVk, byte bScan, uint flags, UIntPtr extra);

    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int count);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    public static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint flags);

    [DllImport("user32.dll")]
    public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
    public const uint SWP_SHOWWINDOW = 0x0040;
    public const uint WM_CLOSE = 0x0010;

    public static void SendCaptureHotkey()
    {
        keybd_event(0x11, 0, 0, UIntPtr.Zero);
        keybd_event(0x12, 0, 0, UIntPtr.Zero);
        keybd_event(0x43, 0, 0, UIntPtr.Zero);
        Thread.Sleep(40);
        keybd_event(0x43, 0, 2, UIntPtr.Zero);
        keybd_event(0x12, 0, 2, UIntPtr.Zero);
        keybd_event(0x11, 0, 2, UIntPtr.Zero);
    }

    public static List<string> Windows(uint targetPid)
    {
        var result = new List<string>();
        EnumWindows((h, l) =>
        {
            GetWindowThreadProcessId(h, out var pid);
            if (pid == targetPid && IsWindowVisible(h))
            {
                var sb = new StringBuilder(512);
                GetWindowText(h, sb, sb.Capacity);
                if (sb.Length > 0) result.Add(h.ToInt64() + "|" + sb.ToString());
            }
            return true;
        }, IntPtr.Zero);
        return result;
    }
}
'@

$root = 'D:\Company\数据\20261126 文件随手存'
$exe = Join-Path $root 'dist\ClipNest\ClipNest.exe'
$data = Join-Path $env:LOCALAPPDATA 'ClipNest'

Set-Clipboard -Value ''
$p = Start-Process -FilePath $exe -PassThru
Start-Sleep -Seconds 5

Set-Clipboard -Value '随手存手动捕获测试：只有按 Ctrl+Alt+C 才保存'
Start-Sleep -Seconds 2

[ManualProbe2]::SendCaptureHotkey()
Start-Sleep -Seconds 2

$proc = Get-Process -Id $p.Id -ErrorAction SilentlyContinue
if (-not $proc) { throw 'APP EXITED' }

$hwnd = $proc.MainWindowHandle
$bmp = [System.Drawing.Bitmap]::new(1200, 780)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$hdc = $g.GetHdc()
$ok = [ManualProbe2]::PrintWindow($hwnd, $hdc, 2)
$g.ReleaseHdc($hdc)
$g.Dispose()
$manualOut = Join-Path $root 'manual-capture-preview.png'
$bmp.Save($manualOut, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
Write-Output "MANUAL_SCREENSHOT=$manualOut PRINTWINDOW=$ok"

$uiaRoot = [System.Windows.Automation.AutomationElement]::RootElement
$pidCond = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $proc.Id)
$mainNameCond = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, '随手存 · ClipNest')
$mainWindow = $uiaRoot.FindFirst([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.AndCondition]::new($pidCond, $mainNameCond))
$buttonType = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)

for ($i = 0; $i -lt 4; $i++) {
    $deleteName = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, '删除')
    $deleteButton = $mainWindow.FindFirst([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.AndCondition]::new($deleteName, $buttonType))
    if (-not $deleteButton) { break }
    $deleteButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Start-Sleep -Milliseconds 900
}
Write-Output 'TEST_ITEM_DELETED'

$settingsName = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, '设置')
$settingsButton = $mainWindow.FindFirst([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.AndCondition]::new($settingsName, $buttonType))
if ($settingsButton) {
    $settingsButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}
Start-Sleep -Seconds 3

$windows = [ManualProbe2]::Windows([uint32]$proc.Id)
$settingsLine = $windows | Where-Object { $_ -like '*设置*' } | Select-Object -First 1
if ($settingsLine) {
    $settingsHwnd = [IntPtr]([int64]($settingsLine -split '\|')[0])
    [ManualProbe2]::SetWindowPos($settingsHwnd, [ManualProbe2]::HWND_TOPMOST, 100, 50, 580, 1100, [ManualProbe2]::SWP_SHOWWINDOW) | Out-Null
    Start-Sleep -Seconds 1
    $bmp2 = [System.Drawing.Bitmap]::new(580, 1100)
    $g2 = [System.Drawing.Graphics]::FromImage($bmp2)
    $hdc2 = $g2.GetHdc()
    $ok2 = [ManualProbe2]::PrintWindow($settingsHwnd, $hdc2, 2)
    $g2.ReleaseHdc($hdc2)
    $g2.Dispose()
    $settingsOut = Join-Path $root 'settings-preview.png'
    $bmp2.Save($settingsOut, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp2.Dispose()
    Write-Output "SETTINGS_SCREENSHOT=$settingsOut PRINTWINDOW=$ok2"
    [ManualProbe2]::PostMessage($settingsHwnd, [ManualProbe2]::WM_CLOSE, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
}

Stop-Process -Id $proc.Id -Force
Set-Clipboard -Value ''

$blobCount = (Get-ChildItem (Join-Path $data 'blobs') -Recurse -File -ErrorAction SilentlyContinue | Measure-Object).Count
$thumbCount = (Get-ChildItem (Join-Path $data 'thumbs') -Recurse -File -ErrorAction SilentlyContinue | Measure-Object).Count
$dbBytes = (Get-ChildItem (Join-Path $data 'db') -File | Measure-Object -Property Length -Sum).Sum
Write-Output "BLOBS=$blobCount THUMBS=$thumbCount DB=$dbBytes"
