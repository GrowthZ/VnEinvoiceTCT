param(
    [ValidateSet('Unit', 'Integration', 'UI', 'All')]
    [string]$Suite = 'Unit',
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',
    [string]$Filter,
    [switch]$NoRestore
)

$ErrorActionPreference = 'Stop'
$localSdk = Join-Path $PSScriptRoot '.tools/dotnet/dotnet.exe'
$dotnetExe = if (Test-Path -LiteralPath $localSdk) { $localSdk } else { 'dotnet' }
$previousCliHome = $env:DOTNET_CLI_HOME
$previousPackages = $env:NUGET_PACKAGES

Push-Location -LiteralPath $PSScriptRoot
try {
    if ($dotnetExe -eq $localSdk) {
        $env:DOTNET_CLI_HOME = Join-Path $PSScriptRoot '.tools/cli'
        $env:NUGET_PACKAGES = Join-Path $PSScriptRoot '.tools/packages'
    }

    $projects = switch ($Suite) {
        'Unit' {
            'tests/VnEinvoice.Core.Tests/VnEinvoice.Core.Tests.csproj'
            'tests/VnEinvoice.Application.Tests/VnEinvoice.Application.Tests.csproj'
        }
        'All' { 'VnEinvoiceManager.sln' }
        default { 'tests/VnEinvoice.Integration.Tests/VnEinvoice.Integration.Tests.csproj' }
    }
    $testFilter = if ($Suite -eq 'All') { $Filter } else { "Category=$Suite" }
    if ($Filter -and $Suite -ne 'All') { $testFilter = "($testFilter)&($Filter)" }

    foreach ($project in $projects) {
        $testArguments = @('test', $project, '-c', $Configuration,
            '--logger', 'trx', '--results-directory', (Join-Path $PSScriptRoot "artifacts/tests/$Suite"))
        if ($testFilter) { $testArguments += @('--filter', $testFilter) }
        if ($NoRestore) { $testArguments += '--no-restore' }
        & $dotnetExe @testArguments
        if ($LASTEXITCODE -ne 0) { throw "Tests failed for $project (exit code $LASTEXITCODE)." }
    }
}
finally {
    $env:DOTNET_CLI_HOME = $previousCliHome
    $env:NUGET_PACKAGES = $previousPackages
    Pop-Location
}
