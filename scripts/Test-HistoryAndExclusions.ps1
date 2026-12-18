param([string]$RevitPath='C:/Program Files/Autodesk/Revit 2023')
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$folder=Join-Path $repo ('.build/history-tests/'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $folder -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $repo 'src/SectionCheck/release/SectionCheck.dll') -Destination $folder
$compiler=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$runner=Join-Path $folder 'HistoryAndExclusionsTests.exe'
& $compiler /nologo /target:exe /platform:x64 ("/out:"+$runner) ("/reference:"+(Join-Path $folder 'SectionCheck.dll')) /reference:System.Core.dll (Join-Path $repo 'tests/HistoryAndExclusionsTests.cs')
if($LASTEXITCODE -ne 0){throw 'History regression compilation failed'}
& $runner $RevitPath (Join-Path $folder 'reports')
if($LASTEXITCODE -ne 0){throw 'History and exclusions regression failed'}
