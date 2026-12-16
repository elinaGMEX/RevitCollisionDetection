param([string]$RevitPath='C:\Program Files\Autodesk\Revit 2023',[string]$LegacySnapshot)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$folder=Join-Path $repo '.build/project-exclusion-tests'
New-Item -ItemType Directory -Path $folder -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $repo 'src/SectionCheck/release/SectionCheck.dll') -Destination $folder -Force
$compiler=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$runner=Join-Path $folder 'ProjectExclusionTests.exe'
& $compiler /nologo /target:exe /platform:x64 ('/out:'+$runner) ('/reference:'+(Join-Path $folder 'SectionCheck.dll')) /reference:System.Core.dll (Join-Path $repo 'tests/ProjectExclusionTests.cs')
if($LASTEXITCODE -ne 0){throw 'Shared exclusion tests failed to compile'}
if($LegacySnapshot){& $runner $RevitPath $LegacySnapshot}else{& $runner $RevitPath}
if($LASTEXITCODE -ne 0){throw 'Shared exclusion tests failed'}
