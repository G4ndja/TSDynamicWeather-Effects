param(
    [string]$TaleSpireManagedDir,
    [string]$GaleProfileDir
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$properties = @()
if ($TaleSpireManagedDir) { $properties += "-p:TaleSpireManagedDir=$TaleSpireManagedDir" }
if ($GaleProfileDir) { $properties += "-p:GaleProfileDir=$GaleProfileDir" }
dotnet build (Join-Path $root 'TSDynamicWeatherEffects.csproj') -c Release --nologo @properties
if ($LASTEXITCODE -ne 0) { throw 'Release compilation failed.' }

$manifestFile = Join-Path $root 'package/manifest.json'
$manifest = Get-Content -LiteralPath $manifestFile -Raw -Encoding utf8 | ConvertFrom-Json
$dllName = $manifest.name + '.dll'
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force -Path $dist | Out-Null
$archive = Join-Path $dist ($manifest.name + '-' + $manifest.version_number + '.zip')
$temp = Join-Path $dist ([Guid]::NewGuid().ToString('N') + '.tmp')
Add-Type -AssemblyName System.IO.Compression.FileSystem
try {
    $zip = [IO.Compression.ZipFile]::Open($temp, [IO.Compression.ZipArchiveMode]::Create)
    try {
        $files = [ordered]@{
            'manifest.json' = $manifestFile
            'README.md' = Join-Path $root 'README.md'
            'NOTICE.txt' = Join-Path $root 'package/NOTICE.txt'
            'icon.png' = Join-Path $root 'package/icon.png'
            "plugins/$dllName" = Join-Path $root "bin/Release/netstandard2.1/$dllName"
        }
        foreach ($entry in $files.GetEnumerator()) {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $entry.Value, $entry.Key) | Out-Null
        }
    }
    finally { $zip.Dispose() }
    Move-Item -LiteralPath $temp -Destination $archive -Force
}
finally { if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp } }
Write-Output $archive
