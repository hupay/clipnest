param(
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot

dotnet build (Join-Path $root 'ClipNest.sln') -c $Configuration

$output = Join-Path $root 'dist\ClipNest'
Write-Host ''
Write-Host "构建输出: $output"
Write-Host "可执行文件: $(Join-Path $output 'ClipNest.exe')"
