[CmdletBinding()]
param([switch]$Experiment, [switch]$SisuExperiment, [switch]$PortableTest, [string]$OutputPath, [string]$Version)

$ErrorActionPreference = 'Stop'
if ($SisuExperiment -and -not $Experiment) { throw 'SISU solo se compila con -Experiment; no se reemplaza el publish de distribución.' }
$workspaceRoot = Split-Path -Parent $PSScriptRoot
$projectPath = Join-Path $workspaceRoot 'DestinyLauncher\DestinyLauncher.csproj'
$outputFolder = if ($Experiment -and $PortableTest) { 'artifacts/redesign/actual/portable' } elseif ($Experiment) { 'publish-experiment' } else { 'publish' }
$outputPath = if ($OutputPath) { [IO.Path]::GetFullPath($OutputPath) } else { Join-Path $workspaceRoot $outputFolder }
$localSdkPath = Join-Path $env:LOCALAPPDATA 'Programs\dotnet-sdk-10.0.401\dotnet.exe'

if (-not (Test-Path -LiteralPath $projectPath)) {
    throw "No se encontró el proyecto: $projectPath"
}

if ((Test-Path -LiteralPath $outputPath) -and
    ((Get-Item -LiteralPath $outputPath -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw "La salida no puede ser un enlace o una unión de directorios: $outputPath"
}
if ($Experiment -and $PortableTest -and (Test-Path -LiteralPath (Join-Path $outputPath '.checkpoint')) -and
    (Test-Path -LiteralPath (Join-Path $outputPath 'DestinyLauncher.exe'))) {
    throw "Esta copia está protegida como checkpoint. Elige otra carpeta de salida."
}
$runningOutput = Get-Process DestinyLauncher -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -eq (Join-Path $outputPath 'DestinyLauncher.exe') }
if ($runningOutput) { throw "Cierra el launcher de $outputFolder antes de volver a publicarlo." }

New-Item -ItemType Directory -Path $outputPath -Force | Out-Null
$dotnetCommand = if (Test-Path -LiteralPath $localSdkPath) {
    $localSdkPath
} else {
    (Get-Command dotnet -ErrorAction Stop).Source
}

$sdkVersion = & $dotnetCommand --version
if ($LASTEXITCODE -ne 0 -or $sdkVersion -notmatch '^10\.') {
    throw "Destiny Launcher requiere el SDK de .NET 10. SDK detectado: $sdkVersion"
}

$publishArgs = @(
    'publish', $projectPath,
    '--configuration', 'Release',
    '--runtime', 'win-x64',
    '--self-contained', 'true',
    '--output', $outputPath,
    '-p:PublishSingleFile=true',
    '-p:EnableCompressionInSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:DebugType=None',
    '-p:DebugSymbols=false'
)

if ($SisuExperiment) { $publishArgs += '-p:SisuExperiment=true' }
if ($PortableTest) { $publishArgs += '-p:PortableTest=true' }
if ($Version) {
    if ($Version -cnotmatch '^\d+\.\d+\.\d+(-beta\.[1-9]\d*)?$') { throw 'Usa X.Y.Z o X.Y.Z-beta.N.' }
    $numericVersion = $Version.Split('-')[0]
    $publishArgs += @("-p:Version=$Version", "-p:AssemblyVersion=$numericVersion.0", "-p:FileVersion=$numericVersion.0")
}
& $dotnetCommand @publishArgs
if ($LASTEXITCODE -ne 0) {
    exit $LASTEXITCODE
}

Write-Output "Launcher actualizado en $outputPath\DestinyLauncher.exe"

if ($Experiment -and $PortableTest) {
    & (Join-Path $PSScriptRoot 'Rotate-PortableBuilds.ps1') -PublishedPath $outputPath
}
