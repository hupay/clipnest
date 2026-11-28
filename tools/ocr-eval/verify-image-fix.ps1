$ErrorActionPreference = 'Stop'

try { Add-Type -AssemblyName System.Drawing.Common } catch { Add-Type -AssemblyName System.Drawing }
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;

public static class ImageFixProbe
{
    [DllImport("user32.dll")]
    public static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint flags);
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

$uiaRoot = [System.Windows.Automation.AutomationElement]::RootElement
$pidCond = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ProcessIdProperty, $proc.Id)
$mainNameCond = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, '随手存 · ClipNest')
$mainWindow = $uiaRoot.FindFirst([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.AndCondition]::new($pidCond, $mainNameCond))
$buttonType = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)

if ($mainWindow) {
    $reclassifyName = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, '作为图片预览')
    $reclassifyButton = $mainWindow.FindFirst([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.AndCondition]::new($reclassifyName, $buttonType))
    if ($reclassifyButton) {
        $reclassifyButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Write-Output 'RECLASSIFY_CLICKED'
    } else {
        Write-Output 'RECLASSIFY_BUTTON_NOT_FOUND'
    }
}
Start-Sleep -Seconds 4

if ($mainWindow) {
    $gridName = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, '网格')
    $gridButton = $mainWindow.FindFirst([System.Windows.Automation.TreeScope]::Descendants, [System.Windows.Automation.AndCondition]::new($gridName, $buttonType))
    if ($gridButton) {
        $gridButton.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        Write-Output 'GRID_CLICKED'
    }
}
Start-Sleep -Seconds 2

$hwnd = $proc.MainWindowHandle
$bmp = [System.Drawing.Bitmap]::new(1200, 780)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$hdc = $g.GetHdc()
$ok = [ImageFixProbe]::PrintWindow($hwnd, $hdc, 2)
$g.ReleaseHdc($hdc)
$g.Dispose()
$out = Join-Path $root 'image-fix-preview.png'
$bmp.Save($out, [System.Drawing.Imaging.ImageFormat]::Png)
$bmp.Dispose()
Write-Output "SCREENSHOT=$out PRINTWINDOW=$ok"

Stop-Process -Id $proc.Id -Force
Start-Sleep -Seconds 1

Set-Location $root
Write-Output '--- DB ---'
dotnet run --project tools/inspect-db/InspectDb.csproj -c Release 2>&1 | Select-Object -Last 20

$blobCount = (Get-ChildItem (Join-Path $data 'blobs') -Recurse -File -ErrorAction SilentlyContinue | Measure-Object).Count
$thumbCount = (Get-ChildItem (Join-Path $data 'thumbs') -Recurse -File -ErrorAction SilentlyContinue | Measure-Object).Count
Write-Output "BLOBS=$blobCount THUMBS=$thumbCount"
Set-Clipboard -Value ''
