param([string]$RevitPath='C:\Program Files\Autodesk\Revit 2023')
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$folder=Join-Path $repo '.build/signature-tests'
New-Item -ItemType Directory -Path $folder -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $repo 'src/SectionCheck/release/SectionCheck.dll') -Destination $folder -Force
$compiler=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$runner=Join-Path $folder 'SignatureStabilityTests.exe'
& $compiler /nologo /target:exe /platform:x64 ('/out:'+$runner) ('/reference:'+(Join-Path $folder 'SectionCheck.dll')) /reference:System.Core.dll (Join-Path $repo 'tests/SignatureStabilityTests.cs')
if($LASTEXITCODE -ne 0){throw 'Signature test compilation failed.'}
& $runner $RevitPath $folder
if($LASTEXITCODE -ne 0){throw 'Unchanged settings produced different signatures. See .build/signature-tests/signature-stability-results.json.'}
