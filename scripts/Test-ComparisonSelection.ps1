param([string]$AssemblyPath,[string]$RevitPath='C:\Program Files\Autodesk\Revit 2023',[string]$ScreenshotFolder)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
if(!$AssemblyPath){$AssemblyPath=Join-Path $repo 'src/SectionCheck/release/SectionCheck.dll'}
$folder=Join-Path $repo '.build/comparison-selection-tests'
New-Item -ItemType Directory -Path $folder -Force | Out-Null
Copy-Item -LiteralPath $AssemblyPath -Destination (Join-Path $folder 'SectionCheck.dll') -Force
$compiler=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$runner=Join-Path $folder 'ComparisonSelectionTests.exe'
& $compiler /nologo /target:exe /platform:x64 ('/out:'+$runner) ('/reference:'+(Join-Path $folder 'SectionCheck.dll')) /reference:System.Core.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll (Join-Path $repo 'tests/ComparisonSelectionTests.cs')
if($LASTEXITCODE -ne 0){throw 'Comparison tests failed to compile.'}
& $runner $RevitPath $ScreenshotFolder
if($LASTEXITCODE -ne 0){throw 'Comparison tests failed.'}
