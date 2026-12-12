param([string]$Destination=(Join-Path (Split-Path $PSScriptRoot -Parent) '.build/revit2023'))
$ErrorActionPreference='Stop'
$lock=Get-Content -LiteralPath (Join-Path $PSScriptRoot 'revit-api.lock.json') -Raw | ConvertFrom-Json
New-Item -ItemType Directory -Path $Destination -Force | Out-Null
Add-Type -AssemblyName System.IO.Compression.FileSystem
foreach($package in $lock.packages){
 $id=$package.id.ToLowerInvariant()
 $url='https://api.nuget.org/v3-flatcontainer/'+$id+'/'+$lock.version+'/'+$id+'.'+$lock.version+'.nupkg'
 $temporary=Join-Path $Destination ([Guid]::NewGuid().ToString('N')+'.nupkg')
 try{
  & curl.exe -fsSL --retry 3 --connect-timeout 20 --max-time 120 $url -o $temporary
  if($LASTEXITCODE -ne 0){throw ('Download failed: '+$package.id)}
  if((Get-FileHash -LiteralPath $temporary -Algorithm SHA256).Hash -ne $package.sha256){throw ('Package checksum mismatch: '+$package.id)}
  $archive=[IO.Compression.ZipFile]::OpenRead($temporary)
  try{
   $entry=$archive.GetEntry('ref/net48/'+$package.assembly)
   if(!$entry){throw ('Reference assembly not found: '+$package.assembly)}
   $inputStream=$entry.Open()
   try{
    $outputStream=[IO.File]::Create((Join-Path $Destination $package.assembly))
    try{$inputStream.CopyTo($outputStream)}finally{$outputStream.Dispose()}
   }finally{$inputStream.Dispose()}
  }finally{$archive.Dispose()}
 }finally{if(Test-Path -LiteralPath $temporary){Remove-Item -LiteralPath $temporary}}
}
Write-Output ([IO.Path]::GetFullPath($Destination))
