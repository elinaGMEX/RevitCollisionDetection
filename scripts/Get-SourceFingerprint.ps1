$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$files=@(Get-ChildItem -LiteralPath (Join-Path $repo 'src') -File -Recurse | Where-Object {$_.FullName -notmatch '\\release\\|\\bin\\|\\obj\\'}) + @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.ps1' -File) + @(Get-Item -LiteralPath (Join-Path $repo 'tests\NativeAudit\UpdateNativeDriver.cs'))
$files+=@(Get-Item -LiteralPath (Join-Path $repo 'tests\NativeAudit\HotUpdateAcceptance.cs'))
$files+=@(Get-Item -LiteralPath (Join-Path $repo 'tests\NativeAudit\ProjectExclusionNativeDriver.cs'))
$files+=@(Get-ChildItem -LiteralPath (Join-Path $repo 'tests/NativeAudit') -Filter '*.cs' -File)
$sha=[Security.Cryptography.SHA256]::Create()
try{
 $records=foreach($file in ($files | Sort-Object FullName -Unique)){
  $bytes=[IO.File]::ReadAllBytes($file.FullName)
  if($file.Extension -in @('.cs','.ps1','.json','.svg')){$text=[Text.Encoding]::UTF8.GetString($bytes).TrimStart([char]0xFEFF).Replace("`r`n","`n");$bytes=[Text.Encoding]::UTF8.GetBytes($text)}
  $hash=[BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-','')
  $file.FullName.Substring($repo.Length+1).Replace('\','/')+':'+$hash
 }
 [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes(($records -join "`n")))).Replace('-','')
}finally{$sha.Dispose()}
