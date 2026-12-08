# Builds the Windows release zip of Nodus (net48 + Tekla, win-x64).
#   powershell -ExecutionPolicy Bypass -File tools\make-release.ps1 -Version 0.3.3
# Result: publish\nodus-v<Version>_win-x64.zip (contains only the publish folder, no bin\ build output).
param([Parameter(Mandatory = $true)][string]$Version)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root 'publish\win-x64'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
dotnet publish (Join-Path $root 'src\Nodus\Nodus.csproj') -c Release -f net48 -r win-x64 --self-contained false -o $out
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }
$zip = Join-Path $root "publish\nodus-v$($Version)_win-x64.zip"
if (Test-Path $zip) { Remove-Item $zip -Force }
Compress-Archive -Path (Join-Path $out '*') -DestinationPath $zip -CompressionLevel Optimal
'{0}  {1:N1} MB' -f $zip, ((Get-Item $zip).Length / 1MB)
