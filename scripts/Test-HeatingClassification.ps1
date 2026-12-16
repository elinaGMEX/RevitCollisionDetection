param([string]$RevitPath='C:\Program Files\Autodesk\Revit 2023')
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$folder=Join-Path $repo '.build/heating-tests'
New-Item -ItemType Directory -Path $folder -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $repo 'src/SectionCheck/release/SectionCheck.dll') -Destination $folder -Force
$compiler=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$runner=Join-Path $folder 'HeatingClassificationTests.exe'
& $compiler /nologo /target:exe /platform:x64 ('/out:'+$runner) ('/reference:'+(Join-Path $folder 'SectionCheck.dll')) ('/reference:'+(Join-Path $RevitPath 'RevitAPI.dll')) /reference:System.Core.dll (Join-Path $repo 'tests/HeatingClassificationTests.cs')
if($LASTEXITCODE -ne 0){throw 'Heating classification tests failed to compile'}
& $runner $RevitPath
if($LASTEXITCODE -ne 0){throw 'Heating classification tests failed'}
