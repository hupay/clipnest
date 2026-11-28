param(
    [string]$Configuration = 'Release',
    [switch]$SelfContained,
    [string]$RuntimeFrameworkVersion = '10.0.8'
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$folder = if ($SelfContained) { 'portable' } else { 'framework' }
$output = Join-Path $root "dist\publish\$folder"

if (Test-Path $output) { Remove-Item $output -Recurse -Force }

$selfContainedValue = if ($SelfContained) { 'true' } else { 'false' }

$publishArgs = @(
    'publish',
    (Join-Path $root 'src\ClipNest.App\ClipNest.App.csproj'),
    '-c', $Configuration,
    '-r', 'win-x64',
    '-o', $output,
    "-p:SelfContained=$selfContainedValue",
    "-p:RuntimeFrameworkVersion=$RuntimeFrameworkVersion",
    '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:RestoreIgnoreFailedSources=true',
    '-p:DebugType=None',
    '-p:DebugSymbols=false'
)

# 单文件压缩只支持自包含发布
if ($SelfContained) { $publishArgs += '-p:EnableCompressionInSingleFile=true' }

dotnet @publishArgs

$exe = Join-Path $output 'ClipNest.exe'
if (-not (Test-Path $exe)) { throw "发布失败，未找到 $exe" }

$sizeMb = (Get-Item $exe).Length / 1MB
Write-Host ''
Write-Host "单文件: $exe"
Write-Host ("大小: {0:N1} MB" -f $sizeMb)

if ($SelfContained) {
    Write-Host '自包含：目标机无需安装 .NET 运行时'
} else {
    Write-Host '框架依赖：目标机需安装 .NET 10 Desktop Runtime'
}
