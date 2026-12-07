param(
    [string]$PluginPath = (Join-Path $PSScriptRoot 'mod/bin/Release/net6.0/NR.PrologueWorld.dll'),
    [string]$OutputPath = (Join-Path $PSScriptRoot '../../dist/NIGHT-RUNNERS-3.3.8-Koto-Prologue-F7-Preview.zip')
)

$ErrorActionPreference = 'Stop'
$plugin = (Resolve-Path -LiteralPath $PluginPath).Path
$output = [IO.Path]::GetFullPath($OutputPath)
if ([IO.Path]::GetFileName($plugin) -cne 'NR.PrologueWorld.dll' -or [IO.Path]::GetExtension($output) -cne '.zip') {
    throw 'Supply the Koto Prologue runtime DLL and a ZIP destination.'
}

$files = [ordered]@{
    'BepInEx/plugins/KotoPrologue/NR.PrologueWorld.dll' = $plugin
    'BepInEx/config/nr.prologue.switch.cfg' = Join-Path $PSScriptRoot 'config/nr.prologue.switch.cfg'
    'BepInEx/config/nr.prologue.world.cfg' = Join-Path $PSScriptRoot 'config/nr.prologue.world.cfg'
    'README-Koto-Prologue-RU.txt' = Join-Path $PSScriptRoot 'README-RU.txt'
    'Tools/README-PREPARE-RU.md' = Join-Path $PSScriptRoot 'tools/README-PREPARE-RU.md'
    'Tools/requirements.txt' = Join-Path $PSScriptRoot 'tools/requirements.txt'
    'Tools/prepare_koto_content.py' = Join-Path $PSScriptRoot 'tools/prepare_koto_content.py'
    'Tools/build_koto_batch.py' = Join-Path $PSScriptRoot 'tools/build_koto_batch.py'
    'Tools/koto_sector_index.py' = Join-Path $PSScriptRoot 'tools/koto_sector_index.py'
    'Tools/read_koto_section.py' = Join-Path $PSScriptRoot 'tools/read_koto_section.py'
}

[void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($output))
$temporary = $output + '.' + [guid]::NewGuid().ToString('N') + '.tmp'
try {
    $archive = [IO.Compression.ZipFile]::Open($temporary, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($entry in $files.GetEnumerator()) {
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $entry.Value, $entry.Key)
        }
    } finally {
        $archive.Dispose()
    }
    [IO.File]::Move($temporary, $output, $true)
} finally {
    if (Test-Path -LiteralPath $temporary) { [IO.File]::Delete($temporary) }
}
Get-Item -LiteralPath $output
