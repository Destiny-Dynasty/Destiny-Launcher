# Only manage explicitly registered test publications. Never remove an output
# directory: a portable launcher can share it with accounts and game instances.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$PublishedPath)

$ErrorActionPreference = 'Stop'
$root = Join-Path (Split-Path -Parent $PSScriptRoot) 'artifacts'
$published = [IO.Path]::GetFullPath($PublishedPath).TrimEnd([IO.Path]::DirectorySeparatorChar)
$boundary = $root + [IO.Path]::DirectorySeparatorChar
if (!$published.StartsWith($boundary, [StringComparison]::OrdinalIgnoreCase)) { return }

function Test-BuildFolder([string]$folder) {
    for ($dir = $folder; $dir -ne $root; $dir = Split-Path -Parent $dir) {
        if (!$dir.StartsWith($boundary, [StringComparison]::OrdinalIgnoreCase)) { return $false }
        if ((Get-Item -LiteralPath $dir -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) { return $false }
        if (Test-Path -LiteralPath (Join-Path $dir '.git')) { return $false }
    }
    return !((Get-Item -LiteralPath $root -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)
}

if (!(Test-BuildFolder $published)) { return }
$binary = Join-Path $published 'DestinyLauncher.exe'
if (!(Test-Path -LiteralPath $binary -PathType Leaf)) { return }
$marker = Join-Path $published '.launcher-portable'
if (!(Test-Path -LiteralPath $marker)) { New-Item -ItemType File -Path $marker | Out-Null }

# A separate checkpoint must never displace the regular portable.
if (Test-Path -LiteralPath (Join-Path $published '.checkpoint')) { return }
$builds = foreach ($record in Get-ChildItem -LiteralPath $root -File -Filter '.launcher-portable' -Recurse -Force -ErrorAction SilentlyContinue) {
    $folder = $record.DirectoryName
    if (!(Test-BuildFolder $folder) -or (Test-Path -LiteralPath (Join-Path $folder '.checkpoint'))) { continue }
    Get-Item -LiteralPath (Join-Path $folder 'DestinyLauncher.exe') -ErrorAction SilentlyContinue
}
$running = @(Get-Process -Name DestinyLauncher -ErrorAction SilentlyContinue | ForEach-Object { $_.Path })
foreach ($build in $builds) {
    if ($build.FullName -in $running -or $build.FullName -eq $binary -or !(Test-BuildFolder $build.DirectoryName)) { continue }
    foreach ($name in 'DestinyLauncher.exe','Microsoft.Web.WebView2.Core.xml','Microsoft.Web.WebView2.Wpf.xml','Microsoft.Web.WebView2.WinForms.xml','.launcher-portable') {
        $file = Get-Item -LiteralPath (Join-Path $build.DirectoryName $name) -Force -ErrorAction SilentlyContinue
        if ($file -and !$file.PSIsContainer -and !($file.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            Remove-Item -LiteralPath $file.FullName
        }
    }
    Write-Output "Compilación antigua retirada de $($build.DirectoryName)"
}
