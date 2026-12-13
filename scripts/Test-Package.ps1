param([Parameter(Mandatory=$true)][string]$Archive,[string]$ExpectedCommit)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip=[IO.Compression.ZipFile]::OpenRead([IO.Path]::GetFullPath($Archive))
try{
 $files=@($zip.Entries | Where-Object {$_.Name})
 foreach($name in @('SectionCheck.dll','SectionCheck.dll.sha256','settings.json','Install.cmd','Install.ps1','Uninstall.ps1','README.md')){
  if(@($files | Where-Object Name -eq $name).Count -ne 1){throw ('Missing or duplicate package entry: '+$name)}
 }
 if(@($files | Where-Object {$_.Name -match '^(RevitAPI|RevitAPIUI|AdWindows)\.dll$'}).Count){throw 'Revit reference assemblies must not be shipped.'}
 foreach($script in @($files | Where-Object {$_.Name -like '*.ps1'})){
  $stream=$script.Open()
  try{if($stream.ReadByte() -ne 239 -or $stream.ReadByte() -ne 187 -or $stream.ReadByte() -ne 191){throw ('PowerShell script must use UTF-8 with BOM: '+$script.Name)}}finally{$stream.Dispose()}
 }
 function ReadEntry([string]$name){$entry=$files | Where-Object Name -eq $name;$reader=[IO.StreamReader]::new($entry.Open());try{return $reader.ReadToEnd()}finally{$reader.Dispose()}}
 $dll=$files | Where-Object Name -eq 'SectionCheck.dll'
 $stream=$dll.Open()
 try{$hash=[BitConverter]::ToString([Security.Cryptography.SHA256]::Create().ComputeHash($stream)).Replace('-','')}finally{$stream.Dispose()}
 if((ReadEntry 'SectionCheck.dll.sha256').Split(' ')[0] -ne $hash){throw 'Packaged DLL checksum does not match.'}
 $settings=ReadEntry 'settings.json' | ConvertFrom-Json
 if($settings.Exclusions.Count -or $settings.Scopes.Count -or $settings.StandardMountings.Count -or $settings.ZoneFamilies.Count -or $settings.CollisionNotes.Count){throw 'Default package must not contain project-specific rules.'}
 if($ExpectedCommit){$info=ReadEntry 'build-info.json' | ConvertFrom-Json;if($info.commit -ne $ExpectedCommit){throw 'Package was built from another commit.'}}
 Write-Host ('Package verified: '+$Archive)
}finally{$zip.Dispose()}
