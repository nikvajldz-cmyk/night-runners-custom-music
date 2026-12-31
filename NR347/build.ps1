param([Parameter(Mandatory)][string]$GameDir)
$ErrorActionPreference="Stop"
$g=(Resolve-Path $GameDir).Path
if(!(Test-Path "$g/BepInEx/interop/Assembly-CSharp.dll")){throw "Run BepInEx in 3.4.7 first"}
foreach($f in Get-ChildItem $PSScriptRoot -Recurse -Filter *.csproj){
 dotnet build $f.FullName -c Release "-p:GameDir=$g" -p:SkipCopy=true -p:DebugType=None -p:DebugSymbols=false -p:NuGetAudit=false -v:q
 if($LASTEXITCODE){throw $f.Name}
}
