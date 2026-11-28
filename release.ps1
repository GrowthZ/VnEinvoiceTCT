# Builds, tests and packs the version in Directory.Build.props with Velopack, then publishes it as a
# GitHub release that installed copies pick up on their next start.
#   .\release.ps1                 build + pack + upload to GitHub Releases
#   .\release.ps1 -LocalFeed DIR  build + pack into DIR only (test the update loop without GitHub)
param([string]$LocalFeed, [switch]$SkipTests)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot

$repoUrl = 'https://github.com/GrowthZ/VnEinvoiceTCT'
$packId = 'VnEinvoiceManagerApp' # Install folder %LocalAppData%\VnEinvoiceManagerApp; data stays in %LocalAppData%\VnEinvoiceManager
$version = ([xml](Get-Content -LiteralPath 'Directory.Build.props' -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
if (!$version) { throw 'Version not found in Directory.Build.props.' }

if (!$LocalFeed) {
    # The release tag must point at the code being shipped.
    if (git status --porcelain --untracked-files=no) { throw 'Commit your changes before releasing.' }
    git fetch origin --quiet
    $commit = (git rev-parse HEAD).Trim()
    git merge-base --is-ancestor $commit origin/main
    if ($LASTEXITCODE -ne 0) { throw 'Push the current commit to origin/main before releasing.' }
    if (git ls-remote --tags origin "v$version") { throw "Tag v$version already exists: bump Version in Directory.Build.props." }
}

$vpk = Join-Path $PSScriptRoot '.tools/vpk/vpk.exe'
$env:DOTNET_ROOT = Join-Path $PSScriptRoot '.tools/dotnet'
$env:DOTNET_ROLL_FORWARD = 'Major'
$env:DOTNET_CLI_HOME = Join-Path $PSScriptRoot '.tools/cli'
if (!(Test-Path -LiteralPath $vpk)) {
    & (Join-Path $env:DOTNET_ROOT 'dotnet.exe') tool install vpk --version 1.2.161 --tool-path (Join-Path $PSScriptRoot '.tools/vpk')
    if ($LASTEXITCODE -ne 0) { throw 'Installing vpk failed.' }
}

if (Test-Path -LiteralPath 'publish/win-x64') { Remove-Item -LiteralPath 'publish/win-x64' -Recurse -Force }
& (Join-Path $PSScriptRoot 'build.ps1') -Publish -SkipTests:$SkipTests

# Release notes: this version's CHANGELOG section.
$changelog = Get-Content -LiteralPath 'CHANGELOG.md' -Encoding utf8
$start = [Array]::FindIndex($changelog, [Predicate[string]] { param($l) $l.StartsWith("## $version ") })
if ($start -lt 0) { throw "CHANGELOG.md has no section for $version." }
$end = [Array]::FindIndex($changelog, $start + 1, [Predicate[string]] { param($l) $l.StartsWith('## ') })
if ($end -lt 0) { $end = $changelog.Length }
$notes = Join-Path $PSScriptRoot 'publish/release-notes.md'
$changelog[$start..($end - 1)] | Set-Content -LiteralPath $notes -Encoding utf8

$output = if ($LocalFeed) { $LocalFeed } else { Join-Path $PSScriptRoot 'publish/releases' }
New-Item -ItemType Directory -Force -Path $output | Out-Null
if (!$LocalFeed) {
    $token = (gh auth token).Trim()
    if (!$token) { throw 'Run "gh auth login" first.' }
    # Previous release lets vpk build a small delta package.
    & $vpk download github --repoUrl $repoUrl --token $token -o $output
    if ($LASTEXITCODE -ne 0) { throw 'Downloading the previous release failed.' }
}

& $vpk pack -u $packId -v $version -r win-x64 -p 'publish/win-x64' -e 'VnEinvoice.Desktop.exe' --packTitle 'VN E-Invoice Manager' --icon 'src/VnEinvoice.Desktop/app.ico' --splashImage 'assets/brand/logo-256.png' --packAuthors 'VN E-Invoice' --releaseNotes $notes -o $output
if ($LASTEXITCODE -ne 0) { throw 'vpk pack failed.' }

if (!$LocalFeed) {
    & $vpk upload github --repoUrl $repoUrl --token $token -o $output --publish --releaseName "VN E-Invoice Manager $version" --tag "v$version" --targetCommitish $commit
    if ($LASTEXITCODE -ne 0) { throw 'Uploading the release failed.' }
    Write-Host "Published $version. Installer: $repoUrl/releases/latest/download/$packId-win-Setup.exe"
} else {
    Write-Host "Packed $version into $output"
}
