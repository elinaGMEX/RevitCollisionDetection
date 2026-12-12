param(
 [string]$RevitPath='C:\Program Files\Autodesk\Revit 2023',
 [string]$OutputRoot=(Join-Path (Split-Path $PSScriptRoot -Parent) 'dist'),
 [string]$SourceCommit,
 [string]$BuildUrl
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
foreach($file in @('Install.cmd','Install.ps1','Uninstall.ps1')){
 $original=Join-Path $repo ('installer/'+$file)
 $destination=Join-Path $package $file
 if([IO.Path]::GetExtension($file) -eq '.ps1'){
  # Windows PowerShell 5.1 otherwise treats UTF-8 without BOM as the system ANSI code page.
  $script=[IO.File]::ReadAllText($original,[Text.Encoding]::UTF8) -replace '\r?\n',"`r`n"
  [IO.File]::WriteAllText($destination,$script,[Text.UTF8Encoding]::new($true))
 }else{Copy-Item -LiteralPath $original -Destination $destination -Force}
}
Copy-Item -LiteralPath (Join-Path $repo 'README.md') -Destination $package -Force
New-Item -ItemType Directory -Path (Join-Path $package 'docs') -Force | Out-Null
Get-ChildItem -LiteralPath (Join-Path $repo 'docs') -Filter '*.md' -File | Copy-Item -Destination (Join-Path $package 'docs') -Force
if($SourceCommit){
 if($SourceCommit -notmatch '^[0-9a-fA-F]{40}$'){throw 'SourceCommit must be a full Git commit SHA.'}
 $metadata=[ordered]@{pluginVersion=$version;revitVersion='2023';commit=$SourceCommit;buildUrl=$BuildUrl;builtUtc=[DateTime]::UtcNow.ToString('o')}
 [IO.File]::WriteAllText((Join-Path $package 'build-info.json'),($metadata|ConvertTo-Json),[Text.UTF8Encoding]::new($false))
}
$hash=(Get-FileHash -LiteralPath (Join-Path $package 'SectionCheck.dll') -Algorithm SHA256).Hash
[IO.File]::WriteAllText((Join-Path $package 'SectionCheck.dll.sha256'),$hash+'  SectionCheck.dll',[Text.UTF8Encoding]::new($false))
$archive=$package+'.zip'
Compress-Archive -LiteralPath $package -DestinationPath $archive -Force
Write-Output $archive
