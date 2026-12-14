param([string]$AssemblyPath,[string]$RevitPath='C:\Program Files\Autodesk\Revit 2023')
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
if(!$AssemblyPath){$AssemblyPath=Join-Path $repo 'src/SectionCheck/release/SectionCheck.dll'}
$folder=Join-Path $repo '.build/source-preflight-tests'
New-Item -ItemType Directory -Path $folder -Force | Out-Null
Copy-Item -LiteralPath $AssemblyPath -Destination (Join-Path $folder 'SectionCheck.dll') -Force
$compiler=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$runner=Join-Path $folder 'RequiredSourcesTests.exe'
& $compiler /nologo /target:exe /platform:x64 ('/out:'+$runner) ('/reference:'+(Join-Path $folder 'SectionCheck.dll')) /reference:System.Core.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll (Join-Path $repo 'tests/RequiredSourcesTests.cs')
if($LASTEXITCODE -ne 0){throw 'Required source tests failed to compile.'}
& $runner $RevitPath
if($LASTEXITCODE -ne 0){throw 'Required source tests failed.'}
