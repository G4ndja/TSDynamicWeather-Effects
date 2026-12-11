param(
    [string]$TaleSpireManagedDir,
    [string]$GaleProfileDir,
    [string]$ProfileName = 'ModDevMain',
    [string]$GaleExe = 'C:\Program Files\Gale\gale.exe',
    [switch]$RebuildShader,
    [switch]$SkipTests,
    [switch]$NoInstall,
    [string]$UnityExe
)
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$projectFile = Join-Path $root 'TSDynamicWeatherEffects.csproj'
$manifestFile = Join-Path $root 'package/manifest.json'
$manifest = Get-Content -LiteralPath $manifestFile -Raw -Encoding utf8 | ConvertFrom-Json
$projectVersion = ([xml](Get-Content -LiteralPath $projectFile -Raw)).Project.PropertyGroup.Version
$source = Get-Content -LiteralPath (Join-Path $root 'src/WeatherPlugin.cs') -Raw
$pluginVersion = [regex]::Match($source, 'public const string PluginVersion = "([^"]+)";').Groups[1].Value
$tomlFile = Join-Path $root 'thunderstore.toml'
if (Test-Path -LiteralPath $tomlFile -PathType Leaf) {
    $tomlText = Get-Content -LiteralPath $tomlFile -Raw -Encoding utf8
    $tomlVersion = [regex]::Match($tomlText, 'versionNumber\s*=\s*"([^"]+)"').Groups[1].Value
    if ($tomlVersion -ne $manifest.version_number) {
        throw "Version mismatch in thunderstore.toml ($tomlVersion) vs manifest ($($manifest.version_number))."
    }
}
if (!$manifest.version_number -or $manifest.version_number -ne $projectVersion -or $manifest.version_number -ne $pluginVersion) {
    throw "Version mismatch in manifest ($($manifest.version_number)), csproj ($projectVersion), or WeatherPlugin ($pluginVersion)."
}

if (!$TaleSpireManagedDir) {
    $TaleSpireManagedDir = Join-Path ${env:ProgramFiles(x86)} 'Steam/steamapps/common/TaleSpire/TaleSpire_Data/Managed'
}
if (!(Test-Path -LiteralPath (Join-Path $TaleSpireManagedDir 'Bouncyrock.TaleSpire.Runtime.dll') -PathType Leaf) -or
    !(Test-Path -LiteralPath (Join-Path $TaleSpireManagedDir 'UnityEngine.CoreModule.dll') -PathType Leaf)) {
    throw "TaleSpire DLLs are missing in '$TaleSpireManagedDir'. Pass -TaleSpireManagedDir."
}

if (!$GaleProfileDir) {
    $profiles = Join-Path $env:APPDATA 'com.kesomannen.gale/talespire/profiles'
    foreach ($candidateName in @($ProfileName, 'ModDevMain', 'Default')) {
        if (!$candidateName) { continue }
        $candidate = Join-Path $profiles $candidateName
        if (Test-Path -LiteralPath (Join-Path $candidate 'BepInEx/core/BepInEx.dll') -PathType Leaf) {
            $GaleProfileDir = $candidate
            $ProfileName = $candidateName
            break
        }
    }
}
if (!$GaleProfileDir -or !(Test-Path -LiteralPath (Join-Path $GaleProfileDir 'BepInEx/core/BepInEx.dll') -PathType Leaf)) {
    throw "BepInEx.dll could not be found for Gale profile '$GaleProfileDir'. Pass -GaleProfileDir."
}

$shaderDir = Join-Path $root 'shader'
$bundle = Join-Path $shaderDir 'tsweather.bundle'
if ($RebuildShader -or !(Test-Path -LiteralPath $bundle)) {
    $gameSettings = Join-Path (Split-Path -Parent $TaleSpireManagedDir) 'globalgamemanagers'
    $unityVersion = $null
    if (Test-Path -LiteralPath $gameSettings -PathType Leaf) {
        $header = [byte[]]::new(256)
        $stream = [IO.File]::OpenRead($gameSettings)
        try { $count = $stream.Read($header, 0, $header.Length) }
        finally { $stream.Dispose() }
        $unityVersion = [regex]::Match([Text.Encoding]::ASCII.GetString($header, 0, $count), '20\d\d\.\d+\.\d+[abfp]\d+').Value
    }

    if (!$UnityExe) {
        $hubRoot = Join-Path $env:ProgramFiles 'Unity/Hub/Editor'
        if ($unityVersion -and (Test-Path -LiteralPath (Join-Path $hubRoot "$unityVersion/Editor/Unity.exe") -PathType Leaf)) {
            $UnityExe = Join-Path $hubRoot "$unityVersion/Editor/Unity.exe"
        }
        elseif (Test-Path -LiteralPath $hubRoot) {
            $fallbackEditor = Get-ChildItem -LiteralPath $hubRoot -Directory |
                Where-Object { $_.Name -like '2021.3.*' -and (Test-Path -LiteralPath (Join-Path $_.FullName 'Editor/Unity.exe') -PathType Leaf) } |
                Sort-Object { [version](($_.Name -split 'f')[0]) } -Descending |
                Select-Object -First 1
            if ($fallbackEditor) {
                $UnityExe = Join-Path $fallbackEditor.FullName 'Editor/Unity.exe'
                if ($unityVersion -and $fallbackEditor.Name -ne $unityVersion) {
                    Write-Warning "Using Unity $($fallbackEditor.Name) to build shader bundle (TaleSpire runtime is $unityVersion)."
                }
            }
        }
    }
    if (!$UnityExe -or !(Test-Path -LiteralPath $UnityExe -PathType Leaf)) {
        throw "Unity 2021.3 is required for shader compilation. Install it or pass -UnityExe."
    }
    $editorVersion = ((Get-Item -LiteralPath $UnityExe).VersionInfo.ProductVersion -split ' ')[0]
    if (!$editorVersion) { $editorVersion = '2021.3.28f1' }

    $tempRoot = (Resolve-Path ([IO.Path]::GetTempPath())).Path
    $project = Join-Path $tempRoot ('TSDynamicWeatherShader-' + [Guid]::NewGuid().ToString('N'))
    New-Item -ItemType Directory -Path "$project/Assets/Editor", "$project/Packages", "$project/ProjectSettings" -Force | Out-Null
    try {
        Copy-Item -LiteralPath (Join-Path $shaderDir 'WeatherSurface.shader') -Destination "$project/Assets"
        Copy-Item -LiteralPath (Join-Path $shaderDir 'BuildWeatherShader.cs') -Destination "$project/Assets/Editor"
        Set-Content -LiteralPath "$project/Packages/manifest.json" -Value '{"dependencies":{"com.unity.modules.assetbundle":"1.0.0"}}'
        Set-Content -LiteralPath "$project/ProjectSettings/ProjectVersion.txt" -Value "m_EditorVersion: $editorVersion"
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
        if (Test-Path -LiteralPath $project) {
            $resolved = (Resolve-Path -LiteralPath $project).Path
            if ([IO.Path]::GetDirectoryName($resolved) -eq $tempRoot.TrimEnd('\') -and
                [IO.Path]::GetFileName($resolved).StartsWith('TSDynamicWeatherShader-')) {
                Remove-Item -LiteralPath $resolved -Recurse -Force
            }
        }
    }
}

$msbuildArgs = @(
    "-p:TaleSpireManagedDir=$TaleSpireManagedDir",
    "-p:GaleProfileDir=$GaleProfileDir"
)
dotnet build $projectFile -c Release --nologo @msbuildArgs | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Release compilation failed.' }

if (!$SkipTests) {
    $testProject = Join-Path $root 'tests/Weather.Tests.csproj'
    dotnet run --project $testProject -c Release --nologo @msbuildArgs | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Unit tests failed.' }
}

$modName = $manifest.name
$version = $manifest.version_number
$dllName = $modName + '.dll'
$builtDll = Join-Path $root "bin/Release/netstandard2.1/$dllName"
$dist = Join-Path $root 'dist'
New-Item -ItemType Directory -Force -Path $dist | Out-Null
$archive = Join-Path $dist ($modName + '-' + $version + '.zip')
$temp = Join-Path $dist ([Guid]::NewGuid().ToString('N') + '.tmp')
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
try {
    $zip = [IO.Compression.ZipFile]::Open($temp, [IO.Compression.ZipArchiveMode]::Create)
    try {
        $files = [ordered]@{
            'manifest.json' = $manifestFile
            'README.md' = Join-Path $root 'README.md'
            'CHANGELOG.md' = Join-Path $root 'CHANGELOG.md'
            'LICENSE' = Join-Path $root 'LICENSE'
            'THIRD-PARTY-NOTICES.md' = Join-Path $root 'THIRD-PARTY-NOTICES.md'
            'icon.png' = Join-Path $root 'package/icon.png'
            "plugins/$dllName" = $builtDll
        }
        foreach ($entry in $files.GetEnumerator()) {
            [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $entry.Value, $entry.Key) | Out-Null
        }
    }
    finally { $zip.Dispose() }
    Move-Item -LiteralPath $temp -Destination $archive -Force
}
finally { if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp } }

if (!$NoInstall -and (Test-Path -LiteralPath $GaleExe -PathType Leaf)) {
    $pluginsDir = Join-Path $GaleProfileDir 'BepInEx/plugins'
    $legacyDir = Join-Path $pluginsDir "LocalDev-$modName"
    if (Test-Path -LiteralPath $legacyDir) {
        Remove-Item -LiteralPath $legacyDir -Recurse -Force
    }

    $galeRunning = $null -ne (Get-Process -Name 'gale' -ErrorAction SilentlyContinue)
    $argList = @('--game', 'talespire', '--profile', "`"$ProfileName`"", '--install', "`"$archive`"")
    if (!$galeRunning) { $argList += '--no-gui' }

    Write-Host "Importing $modName v$version into Gale profile '$ProfileName'..." -ForegroundColor Cyan
    $proc = Start-Process -FilePath $GaleExe -ArgumentList ($argList -join ' ') -PassThru -WindowStyle Hidden
    $installedDir = Join-Path $pluginsDir $modName
    $installedDll = Join-Path $installedDir $dllName
    $installedManifest = Join-Path $installedDir 'manifest.json'
    $expectedHash = (Get-FileHash -LiteralPath $builtDll -Algorithm SHA256).Hash
    $verified = $false
    try {
        if (!$galeRunning) {
            if (!$proc.WaitForExit(20000)) { throw 'Gale CLI timed out after 20 seconds.' }
            if ($proc.ExitCode -ne 0) { throw "Gale CLI exited with code $($proc.ExitCode)." }
        }
        for ($attempt = 0; $attempt -lt 60; $attempt++) {
            if ((Test-Path -LiteralPath $installedDll -PathType Leaf) -and
                (Test-Path -LiteralPath $installedManifest -PathType Leaf)) {
                try {
                    $m = Get-Content -LiteralPath $installedManifest -Raw -Encoding utf8 | ConvertFrom-Json
                    $actualHash = (Get-FileHash -LiteralPath $installedDll -Algorithm SHA256 -ErrorAction Stop).Hash
                    if ($m.version_number -eq $version -and $actualHash -eq $expectedHash) {
                        $verified = $true
                        break
                    }
                }
                catch { }
            }
            Start-Sleep -Milliseconds 250
        }
    }
    finally {
        if ($galeRunning -and !$proc.HasExited) {
            Start-Sleep -Milliseconds 400
            try { $proc.Kill() } catch { }
        }
    }
    if (!$verified) {
        throw "Gale did not update '$installedDll' to v$version ($expectedHash) in profile '$ProfileName'."
    }
    Write-Host "Verified Gale installation: $installedDll (v$version, SHA-256 $expectedHash)" -ForegroundColor Green
}

Write-Output $archive
