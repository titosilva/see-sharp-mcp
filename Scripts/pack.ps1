#Requires -Version 5.1
$ErrorActionPreference = 'Stop'

$repoRoot = Resolve-Path "$PSScriptRoot\.."
$project  = "$repoRoot\src\SeeSharp.Mcp\SeeSharp.Mcp.csproj"
$output   = "$repoRoot\nupkgs"

New-Item -ItemType Directory -Force -Path $output | Out-Null

Write-Host "Packing SeeSharp.Mcp..."
dotnet pack $project -c Release -o $output --no-build

if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Write-Host "`nPackage written to $output"
Get-ChildItem "$output\*.nupkg" | Select-Object -ExpandProperty Name
