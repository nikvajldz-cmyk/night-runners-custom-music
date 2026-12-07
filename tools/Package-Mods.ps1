#requires -Version 7.0

<#
.SYNOPSIS
Builds distributable plugin ZIPs for NIGHT-RUNNERS Private Alpha 3.3.8.
.EXAMPLE
./tools/Package-Mods.ps1 -GameDir 'D:\Games\NIGHT-RUNNERS 3.3.8' -Mod render-optimizer
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $GameDir,

    [ValidateSet('All', 'custom-music', 'any-spec', 'real-names', 'game-logic-optimizer', 'render-optimizer', 'drive-view', 'native-hud')]
    [string] $Mod = 'All',

    [string] $OutputDir = (Join-Path $PSScriptRoot '..' 'dist')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$resolvedGame = (Resolve-Path -LiteralPath $GameDir).Path
if (!(Test-Path -LiteralPath (Join-Path $resolvedGame 'BepInEx/core/BepInEx.Core.dll') -PathType Leaf) -or
    !(Test-Path -LiteralPath (Join-Path $resolvedGame 'BepInEx/interop/Assembly-CSharp.dll') -PathType Leaf)) {
    throw 'GameDir must point to a local NIGHT-RUNNERS 3.3.8 installation with BepInEx core and interop assemblies.'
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
    'drive-view' = @{
        Project = 'mod/NR.DriveView.csproj'
        Archive = 'Drive-View'
        Suffix = ''
        Plugin = 'BepInEx/plugins/NR.DriveView/NR.DriveView.dll'
        Extras = [ordered]@{
            'NightTapeCamera/02-Drive-View.ini' = 'NightTapeCamera/02-Drive-View.ini'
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
}

$archiveTime = [System.DateTimeOffset]::new(2000, 1, 1, 0, 0, 0, [System.TimeSpan]::Zero)
$selected = if ($Mod -eq 'All') { $projects.Keys } else { $Mod }
foreach ($modName in $selected) {
    $spec = $projects[$modName]
    $modRoot = Join-Path $repoRoot 'mods' $modName.ToLowerInvariant()
    $project = Join-Path $modRoot $spec.Project
    [xml] $projectXml = Get-Content -LiteralPath $project -Raw
    $versionNode = $projectXml.SelectSingleNode('/Project/PropertyGroup/Version')
    if ($null -eq $versionNode -or [string]::IsNullOrWhiteSpace($versionNode.InnerText)) {
        throw "Version is missing from $project."
    }
    $version = $versionNode.InnerText.Trim()

    & dotnet build $project -c Release "-p:GameDir=$resolvedGame" -p:SkipCopy=true | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw "Build failed for $modName (exit $LASTEXITCODE)."
    }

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

    $zipName = "NIGHT-RUNNERS-3.3.8-$($spec.Archive)-$version$($spec.Suffix).zip"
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
