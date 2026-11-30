param(
    [string]$TaleSpireManagedDir,
    [string]$GaleProfileDir,
    [switch]$RebuildShader,
    [string]$UnityExe
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$projectFile = Join-Path $root 'TSDynamicWeatherEffects.csproj'
$manifestFile = Join-Path $root 'package/manifest.json'
$manifest = Get-Content -LiteralPath $manifestFile -Raw -Encoding utf8 | ConvertFrom-Json
$projectVersion = ([xml](Get-Content -LiteralPath $projectFile -Raw)).Project.PropertyGroup.Version
$source = Get-Content -LiteralPath (Join-Path $root 'src/WeatherPlugin.cs') -Raw
$pluginVersion = [regex]::Match($source, '\[BepInPlugin\("[^"]+",\s*"[^"]+",\s*"([^"]+)"\)\]').Groups[1].Value
if (!$manifest.version_number -or $manifest.version_number -ne $projectVersion -or $manifest.version_number -ne $pluginVersion) {
    throw "Version mismatch in manifest ($($manifest.version_number)), csproj ($projectVersion) or BepInPlugin ($pluginVersion)."
}
if (!$TaleSpireManagedDir) {
    $TaleSpireManagedDir = Join-Path ${env:ProgramFiles(x86)} 'Steam/steamapps/common/TaleSpire/TaleSpire_Data/Managed'
}
if (!(Test-Path -LiteralPath (Join-Path $TaleSpireManagedDir 'Bouncyrock.TaleSpire.Runtime.dll') -PathType Leaf) -or
    !(Test-Path -LiteralPath (Join-Path $TaleSpireManagedDir 'UnityEngine.CoreModule.dll') -PathType Leaf)) {
    throw "TaleSpire DLLs are missing in '$TaleSpireManagedDir'. Pass the game's TaleSpire_Data/Managed directory with -TaleSpireManagedDir."
}
if (!$GaleProfileDir) {
    $profiles = Join-Path $env:APPDATA 'com.kesomannen.gale/talespire/profiles'
    foreach ($profileName in @('Default', 'ModDevMain')) {
        $candidate = Join-Path $profiles $profileName
        if (Test-Path -LiteralPath (Join-Path $candidate 'BepInEx/core/BepInEx.dll') -PathType Leaf) {
            $GaleProfileDir = $candidate
            break
        }
    }
}
if (!$GaleProfileDir -or !(Test-Path -LiteralPath (Join-Path $GaleProfileDir 'BepInEx/core/BepInEx.dll') -PathType Leaf)) {
    throw "BepInEx.dll could not be found for Gale profile '$GaleProfileDir'. Pass a TaleSpire profile with BepInEx using -GaleProfileDir."
}
$shaderDir = Join-Path $root 'shader'
$bundle = Join-Path $shaderDir 'tsweather.bundle'
if ($RebuildShader -or !(Test-Path -LiteralPath $bundle)) {
    $gameSettings = Join-Path (Split-Path -Parent $TaleSpireManagedDir) 'globalgamemanagers'
    if (!(Test-Path -LiteralPath $gameSettings -PathType Leaf)) {
        throw "Cannot detect the game's Unity version without '$gameSettings'."
    }
    $header = [byte[]]::new(256)
    $stream = [IO.File]::OpenRead($gameSettings)
    try { $count = $stream.Read($header, 0, $header.Length) }
    finally { $stream.Dispose() }
    $unityVersion = [regex]::Match([Text.Encoding]::ASCII.GetString($header, 0, $count), '20\d\d\.\d+\.\d+[abfp]\d+').Value
    if (!$unityVersion) { throw "Cannot read the game's Unity version from '$gameSettings'." }
    if (!$UnityExe) { $UnityExe = Join-Path $env:ProgramFiles "Unity/Hub/Editor/$unityVersion/Editor/Unity.exe" }
    if (!(Test-Path -LiteralPath $UnityExe -PathType Leaf)) {
        throw "Unity $unityVersion is required for shader compilation. Install it or pass its Unity.exe with -UnityExe."
    }
    $editorVersion = (Get-Item -LiteralPath $UnityExe).VersionInfo.ProductVersion
    if ($editorVersion -notmatch [regex]::Escape($unityVersion)) {
        throw "The game uses Unity $unityVersion, but '$UnityExe' is version $editorVersion."
    }
    $tempRoot = (Resolve-Path ([IO.Path]::GetTempPath())).Path
    $project = Join-Path $tempRoot ('TSDynamicWeatherShader-' + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path "$project/Assets/Editor", "$project/Packages", "$project/ProjectSettings" -Force | Out-Null
    try {
        Copy-Item -LiteralPath (Join-Path $shaderDir 'WeatherSurface.shader') -Destination "$project/Assets"
        Copy-Item -LiteralPath (Join-Path $shaderDir 'BuildWeatherShader.cs') -Destination "$project/Assets/Editor"
        Set-Content -LiteralPath "$project/Packages/manifest.json" -Value '{"dependencies":{"com.unity.modules.assetbundle":"1.0.0"}}'
        Set-Content -LiteralPath "$project/ProjectSettings/ProjectVersion.txt" -Value "m_EditorVersion: $unityVersion"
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
            if (Test-Path -LiteralPath $log -PathType Leaf) { Get-Content -LiteralPath $log -Tail 60 }
            throw "Unity weather shader build failed with exit code $($unity.ExitCode)."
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
dotnet build $projectFile -c Release --nologo "-p:TaleSpireManagedDir=$TaleSpireManagedDir" "-p:GaleProfileDir=$GaleProfileDir"
if ($LASTEXITCODE -ne 0) { throw 'Release compilation failed.' }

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
