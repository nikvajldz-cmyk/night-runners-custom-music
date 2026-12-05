param(
    [string]$GameDir,
    [string]$OutputDir
)

$ErrorActionPreference = 'Stop'
if (!$GameDir) {
    foreach ($relativePath in 'GameDir.props', 'mods/custom-music/GameDir.props') {
        $path = Join-Path $PSScriptRoot $relativePath
        if (Test-Path -LiteralPath $path -PathType Leaf) {
            $props = [xml](Get-Content -LiteralPath $path -Raw)
            $GameDir = $props.Project.PropertyGroup.GameDir | Where-Object { $_ } | Select-Object -First 1
            if ($GameDir) { break }
        }
    }
}
if (!$GameDir) {
    throw 'Pass -GameDir or set GameDir in a local GameDir.props file. See BUILDING.md.'
}

$arguments = @{ GameDir = $GameDir; Mod = 'custom-music' }
if ($OutputDir) { $arguments.OutputDir = $OutputDir }
& (Join-Path $PSScriptRoot 'tools/Package-Mods.ps1') @arguments
