#Requires -Version 5.1
$ErrorActionPreference = 'Stop'

$repoRoot    = Resolve-Path "$PSScriptRoot\.."
$localFeed   = "$repoRoot\nupkgs"
$nugetSource = 'https://api.nuget.org/v3/index.json'

if (-not $env:NUGET_API_KEY) {
    Write-Error "NUGET_API_KEY environment variable is not set."
    exit 1
}

$packages = Get-ChildItem "$localFeed\*.nupkg" -ErrorAction SilentlyContinue
if (-not $packages) {
    Write-Error "No packages found in $localFeed. Run pack.ps1 first."
    exit 1
}

$package = ($packages | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName

Write-Host "Publishing $([System.IO.Path]::GetFileName($package)) to NuGet.org..."
dotnet nuget push $package `
    --api-key $env:NUGET_API_KEY `
    --source $nugetSource `
    --skip-duplicate

if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "Published successfully."
