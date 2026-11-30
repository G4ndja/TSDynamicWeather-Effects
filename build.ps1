param(
    [string]$TaleSpireManagedDir,
    [string]$GaleProfileDir,
    [switch]$RebuildShader,
    [string]$UnityExe = 'C:\Program Files\Unity\Hub\Editor\2021.3.28f1\Editor\Unity.exe'
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$shaderDir = Join-Path $root 'shader'
$bundle = Join-Path $shaderDir 'tsweather.bundle'
if ($RebuildShader -or !(Test-Path -LiteralPath $bundle)) {
    $tempRoot = (Resolve-Path ([IO.Path]::GetTempPath())).Path
    $project = Join-Path $tempRoot ('TSDynamicWeatherShader-' + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path "$project/Assets/Editor", "$project/Packages", "$project/ProjectSettings" -Force | Out-Null
    try {
        Copy-Item -LiteralPath (Join-Path $shaderDir 'WeatherSurface.shader') -Destination "$project/Assets"
        Copy-Item -LiteralPath (Join-Path $shaderDir 'BuildWeatherShader.cs') -Destination "$project/Assets/Editor"
        Set-Content -LiteralPath "$project/Packages/manifest.json" -Value '{"dependencies":{"com.unity.modules.assetbundle":"1.0.0"}}'
        Set-Content -LiteralPath "$project/ProjectSettings/ProjectVersion.txt" -Value 'm_EditorVersion: 2021.3.28f1'
        $log = Join-Path $project 'unity.log'
        $argsText = '-batchmode -force-d3d11 -quit -projectPath "' + $project +
            '" -executeMethod BuildWeatherShader.Build -logFile "' + $log + '"'
        $unity = Start-Process -FilePath $UnityExe -ArgumentList $argsText -PassThru -WindowStyle Hidden
        if (!$unity.WaitForExit(150000)) {
            $unity.Kill()
            $unity.WaitForExit()
            throw 'Unity weather shader build timed out.'
        }
        $built = Join-Path $project 'Build/tsweather.bundle'
        if ($unity.ExitCode -ne 0 -or !(Test-Path -LiteralPath $built)) {
            Get-Content -LiteralPath $log -Tail 60
            throw 'Unity weather shader build failed.'
        }
        Copy-Item -LiteralPath $built -Destination $bundle -Force
    }
    finally {
        $resolved = (Resolve-Path -LiteralPath $project).Path
        if ([IO.Path]::GetDirectoryName($resolved) -eq $tempRoot.TrimEnd('\') -and
            [IO.Path]::GetFileName($resolved).StartsWith('TSDynamicWeatherShader-')) {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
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
