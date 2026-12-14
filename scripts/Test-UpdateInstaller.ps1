param([Parameter(Mandatory=$true)][string]$Archive)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$folder=Join-Path $repo ('.build\installer-check-'+[Guid]::NewGuid().ToString('N').Substring(0,8))
New-Item -ItemType Directory -Path $folder -Force | Out-Null
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$runner=Join-Path $folder 'UpdateInstallerTests.exe'
& $compiler /nologo /target:exe /main:UpdateInstallerTests ('/out:'+$runner) /reference:System.dll /reference:System.Core.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll (Join-Path $repo 'src\SectionCheck.Loader\UpdateCore.cs') (Join-Path $repo 'src\SectionCheck.Loader\UpdateAssistant.cs') (Join-Path $repo 'tests\UpdateInstallerTests.cs')
if($LASTEXITCODE -ne 0){throw 'Installer tests failed to compile'}
# A short temporary path also exercises the .NET Framework updater without depending on Windows long-path policy.
$testRoot=Join-Path ([IO.Path]::GetTempPath()) ('scupd-'+[Guid]::NewGuid().ToString('N').Substring(0,8))
& $runner ([IO.Path]::GetFullPath($Archive)) $testRoot
if($LASTEXITCODE -ne 0){throw 'Installer tests failed'}
