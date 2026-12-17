param([string]$Python="python",[Parameter(Mandatory=$true)][string]$Game)
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
& ./build-probe.ps1 -Game $Game
if($LASTEXITCODE -ne 0){throw 'Probe build failed'}
& $Python -m PyInstaller --noconfirm --clean --onedir --windowed --name PlayHomeExportWorkbench --add-data 'convert_glb.py;.' --add-data 'rig.py;.' --add-data 'probe/CharacterBridgeProbe.dll;probe' workbench.py
if($LASTEXITCODE -ne 0){throw 'Workbench build failed'}
Copy-Item README.md,LICENSE,THIRD-PARTY.md -Destination dist/PlayHomeExportWorkbench
if(Test-Path licenses){Copy-Item licenses -Destination dist/PlayHomeExportWorkbench -Recurse -Force}
