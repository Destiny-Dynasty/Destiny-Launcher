# Run only in the protected job, after the signing step has dropped its secret.
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'
$repo = 'Destiny-Dynasty/Destiny-Launcher'
$version = $env:RELEASE_VERSION
$tag = "v$version"
if ($env:GITHUB_REPOSITORY -ne $repo -or $env:GITHUB_REF -ne 'refs/heads/main' -or
    $env:GITHUB_SHA -cnotmatch '^[0-9a-f]{40}$' -or $version -cnotmatch '^\d+\.\d+\.\d+(-beta\.[1-9]\d*)?$' -or
    $env:PREVIEW -notin 'true','false' -or $env:PUBLISH -notin 'true','false' -or
    ($version.Contains('-beta.') -ne ($env:PREVIEW -eq 'true'))) { throw 'Unexpected release context.' }

$root = Join-Path $PWD 'artifacts/release'
$names = @('payload/DestinyLauncher-win-x64.zip','installers/DestinyLauncherSetup.exe','installers/DestinyLauncherWebSetup.exe')
foreach ($arch in 'amd64','arm64') {
    $names += "linux/destiny-launcher_${version}_$arch.deb", "linux/destiny-launcher_${version}_$arch.run"
}
foreach ($suffix in '', '-linux-x64', '-linux-arm64') {
    $names += "installers/launcher-update$suffix.json", "installers/launcher-update$suffix.sig"
}
$paths = @($names | ForEach-Object { (Get-Item -LiteralPath (Join-Path $root $_)).FullName })
$digests = @{}
foreach ($path in $paths) {
    $digests[[IO.Path]::GetFileName($path)] = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
}
$sums = Join-Path $root 'SHA256SUMS.txt'
$digests.Keys | Sort-Object | ForEach-Object { "$($digests[$_])  $_" } | Set-Content -LiteralPath $sums -Encoding ascii
$digests['SHA256SUMS.txt'] = (Get-FileHash -LiteralPath $sums -Algorithm SHA256).Hash.ToLowerInvariant()
$paths += $sums
$create = @('release','create',$tag,'--repo',$repo,'--target',$env:GITHUB_SHA,'--draft','--title',"Destiny Launcher $version")
if ($env:PREVIEW -eq 'true') { $create += '--prerelease' }
if ([string]::IsNullOrWhiteSpace($env:CHANGELOG)) { $create += '--generate-notes' }
else {
    $notes = Join-Path $root 'notes.md'
    $env:CHANGELOG -split '\r?\n' | Where-Object { $_.Trim() } | ForEach-Object { "- $($_.Trim())" } | Set-Content -LiteralPath $notes -Encoding utf8NoBOM
    $create += '--notes-file',$notes
}
gh @create @paths
if ($LASTEXITCODE) { throw 'Could not create draft and upload release files.' }
$draft = gh release view $tag --repo $repo --json databaseId,isDraft,isPrerelease,assets,targetCommitish,tagName | ConvertFrom-Json
if ($LASTEXITCODE -or !$draft.isDraft -or $draft.targetCommitish -cne $env:GITHUB_SHA -or $draft.tagName -cne $tag -or
    $draft.isPrerelease -ne ($env:PREVIEW -eq 'true') -or $draft.assets.Count -ne $digests.Count) { throw 'Unexpected draft.' }
foreach ($asset in $draft.assets) {
    if (!$digests.ContainsKey($asset.name) -or $asset.state -ne 'uploaded' -or $asset.digest -cne "sha256:$($digests[$asset.name])") {
        throw 'Uploaded file failed SHA-256 verification. The release remains a draft.'
    }
}
if ($env:PUBLISH -eq 'true') {
    $latest = if ($draft.isPrerelease) { 'false' } else { 'true' }
    if (!$draft.isPrerelease) {
        $current = gh api "repos/$repo/releases/latest" --jq .tag_name
        if ($LASTEXITCODE -or [version]$version -le [version]$current.TrimStart('v')) { throw 'Refusing to replace latest with an older release.' }
    }
    gh api --method PATCH "repos/$repo/releases/$($draft.databaseId)" -F draft=false -f "make_latest=$latest" --jq .html_url
    if ($LASTEXITCODE) { throw 'Could not publish the verified draft.' }
}
