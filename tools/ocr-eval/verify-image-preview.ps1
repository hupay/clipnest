$ErrorActionPreference = 'Stop'

try { Add-Type -AssemblyName System.Drawing.Common } catch { Add-Type -AssemblyName System.Drawing }
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public struct RECT { public int Left, Top, Right, Bottom; }

public static class WinEnum
{
    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);

    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int max);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    public static extern int GetClassName(IntPtr hWnd, StringBuilder text, int max);

    [DllImport("user32.dll")]
    public static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [DllImport("user32.dll")]
    public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdc, uint flags);

    public static List<string> Describe(uint targetPid, out IntPtr viewer)
    {
        IntPtr found = IntPtr.Zero;
        var result = new List<string>();

        EnumWindows((hWnd, _) =>
        {
            GetWindowThreadProcessId(hWnd, out var pid);
            if (pid != targetPid) return true;

            var title = new StringBuilder(512);
            var cls = new StringBuilder(256);
            GetWindowText(hWnd, title, title.Capacity);
            GetClassName(hWnd, cls, cls.Capacity);
            GetWindowRect(hWnd, out var rect);

            result.Add(string.Format("hwnd={0} visible={1} title=[{2}] class=[{3}] rect={4},{5},{6},{7}",
                hWnd, IsWindowVisible(hWnd), title, cls, rect.Left, rect.Top, rect.Right, rect.Bottom));

            if (title.ToString() == "图片预览") found = hWnd;
            return true;
        }, IntPtr.Zero);

        viewer = found;
        return result;
    }
}
'@

$root = 'D:\Company\数据\20261126 文件随手存'
$exe = Join-Path $root 'dist\publish\framework\ClipNest.exe'

Set-Clipboard -Value ''
$p = Start-Process -FilePath $exe -PassThru
Start-Sleep -Seconds 8

$proc = Get-Process -Id $p.Id -ErrorAction SilentlyContinue
if (-not $proc) { throw 'APP EXITED' }

$uiaRoot = [System.Windows.Automation.AutomationElement]::RootElement
$pidCond = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $proc.Id)
$mainNameCond = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, '随手存 · ClipNest')
$mainWindow = $uiaRoot.FindFirst([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.AndCondition]::new($pidCond, $mainNameCond))
$buttonType = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)

if ($mainWindow) {
    $viewName = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, '查看大图')
    $viewButton = $mainWindow.FindFirst([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.AndCondition]::new($viewName, $buttonType))
    if ($viewButton) {
        $viewButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Write-Output 'VIEW_CLICKED'
    }
}
Start-Sleep -Seconds 2

$viewerHwnd = [IntPtr]::Zero
$windows = [WinEnum]::Describe([uint32]$proc.Id, [ref]$viewerHwnd)
Write-Output "WINDOWS=$($windows.Count)"
$windows | ForEach-Object { Write-Output "  $_" }

if ($viewerHwnd -ne [IntPtr]::Zero) {
    $rect = [RECT]::new()
    [WinEnum]::GetWindowRect($viewerHwnd, [ref]$rect) | Out-Null
    $width = [Math]::Max(320, $rect.Right - $rect.Left)
    $height = [Math]::Max(240, $rect.Bottom - $rect.Top)

    $bmp = [System.Drawing.Bitmap]::new($width, $height)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $hdc = $g.GetHdc()
    $ok = [WinEnum]::PrintWindow($viewerHwnd, $hdc, 2)
    $g.ReleaseHdc($hdc)
    $g.Dispose()
    $out = Join-Path $root 'preview-window.png'
    $bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    Write-Output "VIEWER=$viewerHwnd ${width}x${height} PRINTWINDOW=$ok SCREENSHOT=$out"
} else {
    Write-Output 'VIEWER_HWND_NOT_FOUND'
}

Stop-Process -Id $proc.Id -Force
Set-Clipboard -Value ''
