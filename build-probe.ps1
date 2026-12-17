param([Parameter(Mandatory=$true)][string]$Game)
$ErrorActionPreference = 'Stop'
$managed = Join-Path $Game 'PlayHome64bit_Data\Managed'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources = Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'probe') -Filter '*.cs'
$output = Join-Path $PSScriptRoot 'probe\CharacterBridgeProbe.dll'
$references = 'mscorlib.dll','System.dll','System.Core.dll','UnityEngine.dll','UnityEngine.UI.Translation.dll','Assembly-CSharp.dll','IllusionPlugin.dll'
$switches = $references | ForEach-Object { '/reference:' + (Join-Path $managed $_) }
& $compiler /nologo /noconfig /nostdlib+ /target:library "/out:$output" @switches $sources.FullName
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Get-Item -LiteralPath $output
