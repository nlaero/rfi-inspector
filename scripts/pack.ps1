#Requires -Version 5.1
<#
.SYNOPSIS
  Publishes RFI Inspector (win-x64 self-contained) and packs a Velopack installer.

.PARAMETER Version
  SemVer package version (default: read Directory.Build.props <Version>).
#>
param(
    [string] $Version = ""
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

if (-not $Version) {
    $props = Get-Content -Raw (Join-Path $root "Directory.Build.props")
    if ($props -match "<Version>([^<]+)</Version>") {
        $Version = $Matches[1].Trim()
    }
    else {
        throw "Could not read <Version> from Directory.Build.props"
    }
}

Write-Host "Publishing version $Version…"
dotnet publish (Join-Path $root "src/RfiInspector/RfiInspector.csproj") `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:Version=$Version `
    -o (Join-Path $root "artifacts/publish")

dotnet tool update -g vpk --version 1.2.161 2>$null
if ($LASTEXITCODE -ne 0) {
    dotnet tool install -g vpk --version 1.2.161
}

Write-Host "Packing Velopack release…"
vpk pack `
    --packId RfiInspector `
    --packVersion $Version `
    --packDir (Join-Path $root "artifacts/publish") `
    --mainExe RfiInspector.exe `
    --packTitle "RFI Inspector" `
    --packAuthors "Nathan Laero" `
    --channel win `
    --outputDir (Join-Path $root "artifacts/releases")

Write-Host "Installer output: artifacts/releases (Setup.exe + nupkg assets)"
