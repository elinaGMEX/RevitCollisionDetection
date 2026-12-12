param([string]$RevitPath='C:\Program Files\Autodesk\Revit 2023')
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$testFolder=Join-Path $repo '.build/section-tests'
New-Item -ItemType Directory -Path $testFolder -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $repo 'src/SectionCheck/release/SectionCheck.dll') -Destination $testFolder
$compiler=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$runner=Join-Path $testFolder 'SectionSelectionTests.exe'
& $compiler /nologo /target:exe /platform:x64 ('/out:'+$runner) ('/reference:'+(Join-Path $testFolder 'SectionCheck.dll')) /reference:System.Core.dll (Join-Path $repo 'tests/SectionSelectionTests.cs')
if($LASTEXITCODE -ne 0){throw 'Test compilation failed.'}
& $runner $RevitPath
if($LASTEXITCODE -ne 0){throw 'Section selection tests failed.'}
