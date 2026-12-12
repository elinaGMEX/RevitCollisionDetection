param(
 [string]$RevitPath='C:\Program Files\Autodesk\Revit 2023',
 [string]$OutputRoot=(Join-Path (Split-Path $PSScriptRoot -Parent) 'dist')
)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$source=Join-Path $repo 'src/SectionCheck'
& (Join-Path $source 'build.ps1') -RevitPath $RevitPath
$assemblyInfo=Get-Content -LiteralPath (Join-Path $source 'AssemblyInfo.cs') -Raw
$versionMatch=[regex]::Match($assemblyInfo,'AssemblyFileVersion\("(\d+\.\d+\.\d+)\.\d+"\)')
if(!$versionMatch.Success){throw 'AssemblyFileVersion not found.'}
$version=$versionMatch.Groups[1].Value
$package=Join-Path $OutputRoot ('RevitCollisionDetection-'+$version)
New-Item -ItemType Directory -Path $package -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $source 'release/SectionCheck.dll'),(Join-Path $source 'settings.json') -Destination $package -Force
foreach($file in @('Install.cmd','Install.ps1','Uninstall.ps1')){Copy-Item -LiteralPath (Join-Path $repo ('installer/'+$file)) -Destination $package -Force}
Copy-Item -LiteralPath (Join-Path $repo 'README.md') -Destination $package -Force
New-Item -ItemType Directory -Path (Join-Path $package 'docs') -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $repo 'docs/CONFIGURATION.md'),(Join-Path $repo 'docs/TESTING.md') -Destination (Join-Path $package 'docs') -Force
$hash=(Get-FileHash -LiteralPath (Join-Path $package 'SectionCheck.dll') -Algorithm SHA256).Hash
[IO.File]::WriteAllText((Join-Path $package 'SectionCheck.dll.sha256'),$hash+'  SectionCheck.dll',[Text.UTF8Encoding]::new($false))
$archive=$package+'.zip'
Compress-Archive -LiteralPath $package -DestinationPath $archive -Force
Write-Output $archive
