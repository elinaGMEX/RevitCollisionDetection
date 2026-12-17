$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$folder=Join-Path $repo '.build/filter-layout-tests'
New-Item -ItemType Directory -Path $folder -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $repo 'src/SectionCheck/release/SectionCheck.dll') -Destination $folder -Force
$compiler=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$runner=Join-Path $folder 'FilterLayoutTests.exe'
& $compiler /nologo /target:exe /platform:x64 ('/out:'+$runner) ('/reference:'+(Join-Path $folder 'SectionCheck.dll')) /reference:System.Core.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll (Join-Path $repo 'tests/FilterLayoutTests.cs') (Join-Path $repo 'src/SectionCheck/CheckFormFilters.cs')
if($LASTEXITCODE -ne 0){throw 'Filter layout test compilation failed.'}
& $runner (Join-Path $folder 'filters-preview.png')
if($LASTEXITCODE -ne 0){throw 'Filter layout tests failed.'}
