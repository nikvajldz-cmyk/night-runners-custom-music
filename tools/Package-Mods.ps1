#requires -Version 7.0

<#
.SYNOPSIS
Builds distributable mod ZIPs for NIGHT-RUNNERS Private Alpha 3.3.12.
.EXAMPLE
./tools/Package-Mods.ps1 -GameDir 'D:\Games\NIGHT-RUNNERS 3.3.12' -Mod render-optimizer
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $GameDir,

    [ValidateSet('All', 'custom-music', 'any-spec', 'real-names', 'game-logic-optimizer', 'render-optimizer', 'render-optimizer-max', 'drive-view', 'native-hud', 'night-tape', 'night-tape-bepinex', 'night-trip')]
    [string] $Mod = 'All',

    [string] $OutputDir = (Join-Path $PSScriptRoot '..' 'dist')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$resolvedGame = (Resolve-Path -LiteralPath $GameDir).Path
if (!(Test-Path -LiteralPath (Join-Path $resolvedGame 'BepInEx/core/BepInEx.Core.dll') -PathType Leaf) -or
    !(Test-Path -LiteralPath (Join-Path $resolvedGame 'BepInEx/interop/Assembly-CSharp.dll') -PathType Leaf)) {
    throw 'GameDir must point to a local NIGHT-RUNNERS 3.3.12 installation with BepInEx core and interop assemblies.'
}

$resolvedOutput = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDir)
[System.IO.Directory]::CreateDirectory($resolvedOutput) | Out-Null

$projects = [ordered]@{
    'custom-music' = @{
        Project = 'NR.CustomMusic.csproj'
        Archive = 'Custom-Music'
        Suffix = '-Plugin'
        Plugin = 'BepInEx/plugins/NR.CustomMusic/NR.CustomMusic.dll'
        Extras = [ordered]@{
            'BepInEx/config/nr.custommusic.cfg' = 'nr.custommusic.cfg'
            'CustomMusic/PUT_YOUR_MUSIC_HERE.txt' = $null
            'LICENSE' = 'LICENSE'
        }
    }
    'any-spec' = @{
        Project = 'NR.AnySpec.csproj'
        Archive = 'Any-Spec'
        Suffix = '-Plugin'
        Plugin = 'BepInEx/plugins/NR.AnySpec.dll'
        Extras = @{}
    }
    'real-names' = @{
        Project = 'NR.RealNames.csproj'
        Archive = 'Real-Names'
        Suffix = ''
        Plugin = 'BepInEx/plugins/NR.RealNames/NR.RealNames.dll'
        Extras = @{
            'BepInEx/plugins/NR.RealNames/names.json' = 'names.json'
        }
    }
    'game-logic-optimizer' = @{
        Project = 'mod/NR.GameLogicOptimizer.csproj'
        Archive = 'Game-Logic-Optimizer'
        Suffix = ''
        Plugin = 'BepInEx/plugins/NR.GameLogicOptimizer/NR.GameLogicOptimizer.dll'
        Extras = @{
            'BepInEx/config/nr.gamelogicoptimizer.cfg' = 'nr.gamelogicoptimizer.cfg'
        }
    }
    'render-optimizer' = @{
        Project = 'mod/NR.RenderOptimizer.csproj'
        Archive = 'Render-Optimizer'
        Suffix = '-Quality'
        Plugin = 'BepInEx/plugins/NR.RenderOptimizer/NR.RenderOptimizer.dll'
        Extras = @{
            'BepInEx/config/nr.renderoptimizer.cfg' = 'nr.renderoptimizer.cfg'
        }
    }
    'render-optimizer-max' = @{
        Module = 'render-optimizer'
        Project = 'mod/NR.RenderOptimizer.csproj'
        Archive = 'Render-Optimizer'
        Suffix = '-MaximumFps'
        Plugin = 'BepInEx/plugins/NR.RenderOptimizer/NR.RenderOptimizer.dll'
        Extras = @{
            'BepInEx/config/nr.renderoptimizer.cfg' = 'nr.renderoptimizer.maximumfps.cfg'
        }
    }
    'drive-view' = @{
        Project = 'mod/NR.DriveView.csproj'
        Archive = 'Drive-View'
        Suffix = ''
        Plugin = 'BepInEx/plugins/NR.DriveView/NR.DriveView.dll'
        Extras = [ordered]@{
            'NightTapeCamera/02-Drive-View.ini' = 'NightTapeCamera/02-Drive-View.ini'
            'NightTapeCamera/03-Drive-View-FOV.ini' = 'NightTapeCamera/03-Drive-View-FOV.ini'
            'reshade-shaders/Shaders/NightTapeDriveView.fx' = 'reshade-shaders/Shaders/NightTapeDriveView.fx'
            'reshade-shaders/Shaders/NightTapeCamcorder.fx' = '../night-tape/camcorder/reshade-shaders/Shaders/NightTapeCamcorder.fx'
        }
    }
    'native-hud' = @{
        Project = 'mod/NR.NativeHud.csproj'
        Archive = 'Native-HUD'
        Suffix = ''
        Plugin = 'BepInEx/plugins/NR.NativeHud/NR.NativeHud.dll'
        Extras = @{}
    }
    'night-tape-bepinex' = @{
        Module = 'night-tape/native'
        Project = 'NightTapeStudio.csproj'
        Archive = 'Night-Tape-Studio-BepInEx'
        Suffix = ''
        Plugin = 'BepInEx/plugins/NightTapeStudio/NR.NightTapeStudio.dll'
        Extras = @{}
    }
}

$visuals = [ordered]@{
    'night-tape' = @{ Archive = 'Night-Tape'; Version = '1.2.0' }
    'night-trip' = @{ Archive = 'Night-Trip'; Version = '1.0.0' }
}
$archiveTime = [System.DateTimeOffset]::new(2000, 1, 1, 0, 0, 0, [System.TimeSpan]::Zero)
function Write-ModArchive($modName, $version, $archiveName, $files) {
    $zipName = "NIGHT-RUNNERS-3.3.12-$archiveName.zip"
    $zipPath = Join-Path $resolvedOutput $zipName
    $tempZipPath = Join-Path $resolvedOutput ('.' + [guid]::NewGuid().ToString('N') + '.tmp')
    try {
        $zip = [System.IO.Compression.ZipFile]::Open($tempZipPath, [System.IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($file in $files.GetEnumerator()) {
                $entry = $zip.CreateEntry($file.Key, [System.IO.Compression.CompressionLevel]::Optimal)
                $entry.LastWriteTime = $archiveTime
                $entry.ExternalAttributes = 0
                if ($null -eq $file.Value) {
                    continue
                }

                $sourceStream = [System.IO.File]::OpenRead($file.Value)
                try {
                    $entryStream = $entry.Open()
                    try {
                        $sourceStream.CopyTo($entryStream)
                    } finally {
                        $entryStream.Dispose()
                    }
                } finally {
                    $sourceStream.Dispose()
                }
            }
        } finally {
            $zip.Dispose()
        }
        [System.IO.File]::Move($tempZipPath, $zipPath, $true)
    } finally {
        [System.IO.File]::Delete($tempZipPath)
    }

    [pscustomobject]@{
        Mod = $modName
        Version = $version
        Path = $zipPath
        SHA256 = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash
    }
}

$selected = if ($Mod -eq 'All') { @($projects.Keys) + @($visuals.Keys) } else { $Mod }
foreach ($modName in $selected) {
    if ($visuals.Contains($modName)) {
        $spec = $visuals[$modName]
        $tape = Join-Path $repoRoot 'mods/night-tape'
        $files = [ordered]@{'CREDITS.md' = Join-Path $repoRoot 'CREDITS.md'}
        if ($modName -eq 'night-tape') {
            $files['README.md'] = Join-Path $tape 'README.md'
            $files['README-Studio.md'] = Join-Path $tape 'studio/README.md'
            $files['README-Camcorder.md'] = Join-Path $tape 'camcorder/README.md'
            $collections = @(
                @{ Base = $tape; Preset = 'NightTape'; Effect = 'NightTape' },
                @{ Base = Join-Path $tape 'studio'; Preset = 'NightTapeStudio'; Effect = 'NightTapeStudio' },
                @{ Base = Join-Path $tape 'camcorder'; Preset = 'NightTapeCamera'; Effect = 'NightTapeCamcorder' }
            )
        } else {
            $trip = Join-Path $tape 'night-trip'
            $files['README.md'] = Join-Path $trip 'README.md'
            $collections = @(@{ Base = $trip; Preset = 'NightTrip'; Effect = 'NightTrip' })
        }
        foreach ($collection in $collections) {
            $shader = "reshade-shaders/Shaders/$($collection.Effect).fx"
            $files[$shader] = Join-Path $collection.Base $shader
            foreach ($preset in Get-ChildItem -LiteralPath (Join-Path $collection.Base $collection.Preset) -File -Filter '*.ini' | Sort-Object Name) {
                $files["$($collection.Preset)/$($preset.Name)"] = $preset.FullName
            }
        }
        Write-ModArchive $modName $spec.Version "$($spec.Archive)-$($spec.Version)" $files
        continue
    }

    $spec = $projects[$modName]
    $module = if ($spec.ContainsKey('Module')) { $spec.Module } else { $modName.ToLowerInvariant() }
    $modRoot = Join-Path $repoRoot 'mods' $module
    $project = Join-Path $modRoot $spec.Project
    [xml] $projectXml = Get-Content -LiteralPath $project -Raw
    $versionNode = $projectXml.SelectSingleNode('/Project/PropertyGroup/Version')
    if ($null -eq $versionNode -or [string]::IsNullOrWhiteSpace($versionNode.InnerText)) {
        throw "Version is missing from $project."
    }
    $version = $versionNode.InnerText.Trim()

    & dotnet build $project -c Release "-p:GameDir=$resolvedGame" -p:SkipCopy=true | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Build failed for $modName (exit $LASTEXITCODE)." }

    $dllName = [System.IO.Path]::GetFileName($spec.Plugin)
    $dll = Join-Path (Split-Path -Parent $project) 'bin/Release' $dllName
    $files = [ordered]@{
        $spec.Plugin = $dll
        'README.md' = Join-Path $modRoot 'README.md'
        'CREDITS.md' = Join-Path $repoRoot 'CREDITS.md'
    }
    foreach ($extra in $spec.Extras.GetEnumerator()) {
        $files[$extra.Key] = if ($null -ne $extra.Value) { Join-Path $modRoot $extra.Value }
    }
    Write-ModArchive $modName $version "$($spec.Archive)-$version$($spec.Suffix)" $files
}
