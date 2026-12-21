#Requires -Version 5.1
<#
.SYNOPSIS
    Builds the WattHash release zip into artifacts/.
.DESCRIPTION
    Runs the tests first, when the tests folder is there. Then publishes a framework-dependent single file, which needs the .NET 10 Desktop
    Runtime; when it is missing, the exe's .NET launcher shows a message with a download link. Nothing is
    extracted to %TEMP% at run time. The folder is zipped with the README and the licence; debug symbols are
    left out.
#>
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

function Invoke-Dotnet {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($args -join ' ') failed with exit code $LASTEXITCODE" }
}

[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
$version = @($props.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ })[0]
if (-not $version) { throw 'No <Version> in Directory.Build.props' }

if (Test-Path (Join-Path $root 'tests')) { Invoke-Dotnet test WattHash.slnx }

$artifacts = Join-Path $root 'artifacts'
$out = Join-Path $artifacts 'publish'
$zip = Join-Path $artifacts "WattHash-$version-win-x64.zip"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
# '--self-contained false' is read as true by the .NET 10 SDK's command line; '--no-self-contained' is not.
Invoke-Dotnet publish src/WattHash -c Release -r win-x64 --no-self-contained -p:PublishSingleFile=true -o $out

$files = @(Get-ChildItem $out -File | Where-Object { $_.Extension -ne '.pdb' } | ForEach-Object { $_.FullName })
$files += (Join-Path $root 'README.md'), (Join-Path $root 'LICENSE')
Compress-Archive -Path $files -DestinationPath $zip -Force

$exe = Get-Item (Join-Path $out 'WattHash.exe')
Write-Host ('{0}: WattHash.exe {1:N1} MB, zip {2:N1} MB' -f (Split-Path -Leaf $zip), ($exe.Length / 1MB), ((Get-Item $zip).Length / 1MB))
