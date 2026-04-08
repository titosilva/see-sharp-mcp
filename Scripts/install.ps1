#Requires -Version 5.1
$ErrorActionPreference = 'Stop'

$repoRoot  = Resolve-Path "$PSScriptRoot\.."
$localFeed = "$repoRoot\nupkgs"

if (-not (Test-Path "$localFeed\*.nupkg")) {
    Write-Error "No packages found in $localFeed. Run pack.ps1 first."
    exit 1
}

$installed = dotnet tool list -g | Select-String 'seesharp.mcp'

if ($installed) {
    Write-Host "Updating existing installation..."
    dotnet tool update -g SeeSharp.Mcp --add-source $localFeed
} else {
    Write-Host "Installing SeeSharp.Mcp globally..."
    dotnet tool install -g SeeSharp.Mcp --add-source $localFeed
}

if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "Done. Run 'see-sharp-mcp' to verify."
