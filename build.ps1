param([switch]$Publish, [switch]$SkipTests)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$localSdk = Join-Path $PSScriptRoot '.tools/dotnet/dotnet.exe'
$dotnetExe = if (Test-Path -LiteralPath $localSdk) { $localSdk } else { 'dotnet' }
if ($dotnetExe -eq $localSdk) {
    $env:DOTNET_CLI_HOME = Join-Path $PSScriptRoot '.tools/cli'
    $env:NUGET_PACKAGES = Join-Path $PSScriptRoot '.tools/packages'
}
& $dotnetExe restore VnEinvoiceManager.sln
if ($LASTEXITCODE -ne 0) { throw 'Restore failed.' }
& $dotnetExe build VnEinvoiceManager.sln -c Release --no-restore
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
if (!$SkipTests) {
    & $dotnetExe test VnEinvoiceManager.sln -c Release --no-build --logger 'trx;LogFileName=release-tests.trx'
    if ($LASTEXITCODE -ne 0) { throw 'Tests failed.' }
}
if ($Publish) {
    & $dotnetExe publish src/VnEinvoice.Desktop/VnEinvoice.Desktop.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o publish/win-x64
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }
    Copy-Item -LiteralPath 'docs/HUONG_DAN_KHACH_HANG.md' -Destination 'publish/win-x64/HUONG_DAN.md' -Force
    Copy-Item -LiteralPath 'docs/IMPLEMENTATION_STATUS.md' -Destination 'publish/win-x64/IMPLEMENTATION_STATUS.md' -Force
}
