param([Parameter(Mandatory=$true)][string]$Archive,[Parameter(Mandatory=$true)][string]$OutputPath)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$archivePath=[IO.Path]::GetFullPath($Archive)
$target=[IO.Path]::GetFullPath($OutputPath)
New-Item -ItemType Directory -Path (Split-Path $target -Parent) -Force | Out-Null
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $compiler /nologo /target:winexe /platform:x64 /optimize+ ('/out:'+$target) ('/resource:'+$archivePath+',SectionCheck.InitialUpdate.zip') /reference:System.dll /reference:System.Core.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll (Join-Path $repo 'src\SectionCheck.Loader\UpdateCore.cs') (Join-Path $repo 'src\SectionCheck.Loader\UpdateAssistant.cs')
if($LASTEXITCODE -ne 0){throw 'Single-file setup compilation failed'}
$target
