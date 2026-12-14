param([string]$ScreenshotFolder)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$folder=Join-Path $repo '.build/additional-selection-tests'
New-Item -ItemType Directory -Path $folder -Force | Out-Null
$runner=Join-Path $folder 'AdditionalSelectionTests.exe'
$compiler=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
& $compiler /nologo /target:exe /platform:x64 ('/out:'+$runner) /reference:System.Core.dll /reference:System.Drawing.dll /reference:System.Windows.Forms.dll (Join-Path $repo 'src/SectionCheck/AdditionalSelectionRows.cs') (Join-Path $repo 'tests/AdditionalSelectionTests.cs')
if($LASTEXITCODE -ne 0){throw 'Selection test compilation failed.'}
& $runner $ScreenshotFolder
if($LASTEXITCODE -ne 0){throw 'Additional selection tests failed.'}
