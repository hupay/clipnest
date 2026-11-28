$ErrorActionPreference = 'Stop'

try { Add-Type -AssemblyName System.Drawing.Common } catch { Add-Type -AssemblyName System.Drawing }
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
using System.Threading;

public static class SingleFileProbe
{
    [DllImport("user32.dll")]
    public static extern void keybd_event(byte bVk, byte bScan, uint flags, UIntPtr extra);

    [DllImport("user32.dll")]
    public static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint flags);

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
}
'@

$root = 'D:\Company\数据\20261126 文件随手存'
$exe = Join-Path $root 'dist\publish\framework\ClipNest.exe'
$data = Join-Path $env:LOCALAPPDATA 'ClipNest'

Set-Clipboard -Value ''
$p = Start-Process -FilePath $exe -PassThru
Start-Sleep -Seconds 8

$proc = Get-Process -Id $p.Id -ErrorAction SilentlyContinue
if (-not $proc) { throw 'APP EXITED' }
Write-Output "TITLE=[$($proc.MainWindowTitle)]"

# 放一张图片到剪贴板，手动捕获（默认手动模式）
dotnet run --project (Join-Path $root 'tools\ocr-eval\SetClipboardImage\SetClipboardImage.csproj') -c Release -- (Join-Path $root 'main-preview.png') 2>&1 | Out-Null
Start-Sleep -Seconds 2
[SingleFileProbe]::SendCaptureHotkey()
Start-Sleep -Seconds 3

$uiaRoot = [System.Windows.Automation.AutomationElement]::RootElement
$pidCond = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $proc.Id)
$mainNameCond = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, '随手存 · ClipNest')
$mainWindow = $uiaRoot.FindFirst([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.AndCondition]::new($pidCond, $mainNameCond))
$buttonType = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)

if ($mainWindow) {
    $ocrName = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, '识别文字')
    $ocrButton = $mainWindow.FindFirst([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.AndCondition]::new($ocrName, $buttonType))
    if ($ocrButton) {
        $ocrButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Write-Output 'OCR_CLICKED'
    } else {
        Write-Output 'OCR_BUTTON_NOT_FOUND'
    }
}
Start-Sleep -Seconds 8

$hwnd = $proc.MainWindowHandle
$bmp = [System.Drawing.Bitmap]::new(1200, 780)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$hdc = $g.GetHdc()
$ok = [SingleFileProbe]::PrintWindow($hwnd, $hdc, 2)
$g.ReleaseHdc($hdc)
$g.Dispose()
$out = Join-Path $root 'single-file-preview.png'
$bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
Write-Output "SCREENSHOT=$out PRINTWINDOW=$ok"

if ($mainWindow) {
    for ($i = 0; $i -lt 3; $i++) {
        $deleteName = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, '删除')
        $deleteButton = $mainWindow.FindFirst([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.AndCondition]::new($deleteName, $buttonType))
        if (-not $deleteButton) { break }
        $deleteButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Start-Sleep -Milliseconds 900
    }
}
Write-Output 'TEST_ITEM_DELETED'

$run = Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name ClipNest -ErrorAction SilentlyContinue
if ($run) { Write-Output "RUNKEY=$($run.ClipNest)" }

Stop-Process -Id $proc.Id -Force
Set-Clipboard -Value ''

$blobCount = (Get-ChildItem (Join-Path $data 'blobs') -Recurse -File -ErrorAction SilentlyContinue | Measure-Object).Count
$thumbCount = (Get-ChildItem (Join-Path $data 'thumbs') -Recurse -File -ErrorAction SilentlyContinue | Measure-Object).Count
$dbBytes = (Get-ChildItem (Join-Path $data 'db') -File | Measure-Object -Property Length -Sum).Sum
Write-Output "BLOBS=$blobCount THUMBS=$thumbCount DB=$dbBytes"

$log = Join-Path $data 'logs\clipnest.log'
if (Test-Path $log) { Write-Output '--- LOG ---'; Get-Content $log -Tail 8 }
