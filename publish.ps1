# Builds dist\EQParser.exe: one file, with .NET included, so it runs on any 64-bit Windows PC.
# The first run downloads Microsoft's .NET runtime packs from nuget.org into the NuGet cache.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
if (Test-Path dist) { Remove-Item dist -Recurse -Force }
dotnet publish src/EQParser.App -c Release -r win-x64 -o dist -nologo -v q `
    -p:SelfContained=true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=none
Get-ChildItem dist | Select-Object Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } }
