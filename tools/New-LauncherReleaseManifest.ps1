[CmdletBinding(DefaultParameterSetName='Sign')]
param(
    [Parameter(Mandatory,ParameterSetName='Sign')][string]$Version,
    [Parameter(Mandatory,ParameterSetName='Sign')][string]$SetupPath,
    [string]$SigningKeyPath,
    [switch]$UseEnvironmentKey,
    [Parameter(Mandatory,ParameterSetName='Sign')][string]$OutputPath,
    [Parameter(ParameterSetName='Sign')][string[]]$Changelog = @(),
    [Parameter(ParameterSetName='Sign')][string[]]$LinuxPackagePaths = @(),
    [Parameter(Mandatory,ParameterSetName='Check')][switch]$CheckKeyOnly
)
$ErrorActionPreference='Stop'
$root = Split-Path -Parent $PSScriptRoot
if ($UseEnvironmentKey) {
    if ($SigningKeyPath -or -not $env:UPDATE_KEY) { throw 'Se requiere una única clave de entorno.' }
} elseif (-not $SigningKeyPath) {
    $pointer = Join-Path $root '.launcher-signing-path'
    if (-not (Test-Path -LiteralPath $pointer -PathType Leaf)) {
        throw 'Indica -SigningKeyPath o configura la ruta local en .launcher-signing-path.'
    }
    $SigningKeyPath = [IO.File]::ReadAllText($pointer).Trim()
    if (-not [IO.Path]::IsPathFullyQualified($SigningKeyPath)) { throw 'La ruta local de firma debe ser absoluta.' }
}
$rsa = [Security.Cryptography.RSA]::Create()
$public = [Security.Cryptography.RSA]::Create()
function New-VerifiedSignature([byte[]]$Content) {
    $hash = [Security.Cryptography.HashAlgorithmName]::SHA256
    $padding = [Security.Cryptography.RSASignaturePadding]::Pss
    $result = $rsa.SignData($Content, $hash, $padding)
    if (-not $public.VerifyData($Content, $result, $hash, $padding)) {
        throw 'La firma no se puede verificar con la clave pública del launcher.'
    }
    return ,$result
}
try {
    if ($UseEnvironmentKey) {
        try { $rsa.ImportFromPem($env:UPDATE_KEY) }
        finally { $env:UPDATE_KEY = $null }
    } else {
        $rsa.ImportFromPem([IO.File]::ReadAllText([IO.Path]::GetFullPath($SigningKeyPath)))
    }
    $public.ImportFromPem([IO.File]::ReadAllText((Join-Path $root 'DestinyLauncher/Assets/Signing/launcher-update-public.pem')))
    if ([Convert]::ToBase64String($rsa.ExportSubjectPublicKeyInfo()) -cne [Convert]::ToBase64String($public.ExportSubjectPublicKeyInfo())) {
        throw 'La clave privada no corresponde a la clave pública del launcher.'
    }
    if ($CheckKeyOnly) {
        $challenge = [Security.Cryptography.RandomNumberGenerator]::GetBytes(64)
        $null = New-VerifiedSignature $challenge
        Write-Output "Firma local verificada con la clave pública del launcher (RSA $($public.KeySize))."
        return
    }
    if ($Version -cnotmatch '^\d+\.\d+\.\d+(-beta\.[1-9]\d*)?$') { throw 'Usa X.Y.Z o X.Y.Z-beta.N.' }
    if ($Changelog.Count -gt 8 -or @($Changelog | Where-Object { [string]::IsNullOrWhiteSpace($_) -or $_.Length -gt 240 -or $_ -match '[\x00-\x1f\x7f]' }).Count) {
        throw 'Usa hasta ocho notas, de 1 a 240 caracteres cada una, sin saltos de línea.'
    }
    $setup = Get-Item -LiteralPath $SetupPath
    if ($setup.VersionInfo.ProductVersion.Trim() -cne $Version) { throw 'La versión del instalador no coincide.' }
    New-Item -ItemType Directory -Path $OutputPath -Force | Out-Null
    $manifest = [ordered]@{
        schema=1; version=$Version; platform='win-x64'
        installerUrl="https://github.com/Destiny-Dynasty/Destiny-Launcher/releases/download/v$Version/DestinyLauncherSetup.exe"
        size=$setup.Length; sha256=(Get-FileHash -LiteralPath $SetupPath -Algorithm SHA256).Hash.ToLowerInvariant()
        changelog=@($Changelog)
    }
    $bytes=[Text.Encoding]::UTF8.GetBytes(($manifest | ConvertTo-Json -Compress))
    $signature = New-VerifiedSignature $bytes
    [IO.File]::WriteAllBytes((Join-Path $OutputPath 'launcher-update.json'),$bytes)
    [IO.File]::WriteAllBytes((Join-Path $OutputPath 'launcher-update.sig'),$signature)
    foreach ($packagePath in $LinuxPackagePaths) {
        $package = Get-Item -LiteralPath $packagePath
        $platform = switch -Exact ($package.Name) {
            "destiny-launcher_${Version}_amd64.deb" { 'linux-x64' }
            "destiny-launcher_${Version}_arm64.deb" { 'linux-arm64' }
            default { throw "Nombre o versión de paquete Linux inesperado: $($package.Name)" }
        }
        $linuxManifest = [ordered]@{
            schema=1; version=$Version; platform=$platform
            installerUrl="https://github.com/Destiny-Dynasty/Destiny-Launcher/releases/download/v$Version/$($package.Name)"
            size=$package.Length; sha256=(Get-FileHash -LiteralPath $package.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
            changelog=@($Changelog)
        }
        $linuxBytes=[Text.Encoding]::UTF8.GetBytes(($linuxManifest | ConvertTo-Json -Compress))
        $linuxSignature = New-VerifiedSignature $linuxBytes
        [IO.File]::WriteAllBytes((Join-Path $OutputPath "launcher-update-$platform.json"),$linuxBytes)
        [IO.File]::WriteAllBytes((Join-Path $OutputPath "launcher-update-$platform.sig"),$linuxSignature)
    }
} finally { $rsa.Dispose(); $public.Dispose() }
Write-Output "Manifiesto de actualización firmado: $Version"
