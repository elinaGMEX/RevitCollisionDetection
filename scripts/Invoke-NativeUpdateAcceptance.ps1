param([Parameter(Mandatory=$true)][string]$InitialArchive,[Parameter(Mandatory=$true)][string]$OutputDirectory,[string]$RevitPath='C:\Program Files\Autodesk\Revit 2023',[string]$AddinsRoot=(Join-Path $env:APPDATA 'Autodesk\Revit\Addins\2023'))
$ErrorActionPreference='Stop'
if(Get-Process Revit -ErrorAction SilentlyContinue){throw 'Close Revit normally after saving/synchronizing the working model. This script never closes Revit.'}
$repo=Split-Path $PSScriptRoot -Parent
$output=[IO.Path]::GetFullPath($OutputDirectory)
if(Test-Path -LiteralPath (Join-Path $output 'done.json')){throw 'Use a new native test folder; completed results must not be overwritten'}
New-Item -ItemType Directory -Path $output -Force | Out-Null
$feed=Join-Path $repo '.build\updates-feed\DEV'
$tag=[Guid]::NewGuid().ToString('N').Substring(0,8)
$sourceFingerprint=& (Join-Path $PSScriptRoot 'Get-SourceFingerprint.ps1')
$ids=@()
foreach($number in 1..5){$id='dev-native-'+$tag+'-'+$number;$ids+=$id;& (Join-Path $PSScriptRoot 'Build-Update.ps1') -BuildId $id -Channel DEV -FeedRoot $feed -RevitPath $RevitPath -Changes ('Native acceptance version '+$number) | Out-Null}
if((& (Join-Path $PSScriptRoot 'Get-SourceFingerprint.ps1')) -ne $sourceFingerprint){throw 'Source changed while preparing native builds'}
$loader=& (Join-Path $PSScriptRoot 'Build-Loader.ps1') -RevitPath $RevitPath
& (Join-Path $loader 'UpdateAssistant.exe') --root (Join-Path $AddinsRoot 'SectionCheck') --zip ([IO.Path]::GetFullPath($InitialArchive)) --apply-now
if($LASTEXITCODE -ne 0){throw 'Loader migration failed; test registration and Revit launch cancelled'}
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$driver=Join-Path $output 'UpdateNativeDriver.dll'
& $compiler /nologo /target:library /platform:x64 ('/out:'+$driver) /reference:System.dll /reference:System.Core.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll ('/reference:'+(Join-Path $RevitPath 'RevitAPI.dll')) ('/reference:'+(Join-Path $RevitPath 'RevitAPIUI.dll')) ('/reference:'+(Join-Path $loader 'SectionCheck.Loader.dll')) (Join-Path $repo 'tests\NativeAudit\UpdateNativeDriver.cs')
if($LASTEXITCODE -ne 0){throw 'Native driver compilation failed'}
[IO.File]::WriteAllText((Join-Path $output 'native-test.json'),([ordered]@{Output=$output;Feed=$feed;Ids=$ids;SourceFingerprint=$sourceFingerprint}|ConvertTo-Json),[Text.UTF8Encoding]::new($false))
$manifest='<?xml version="1.0" encoding="utf-8"?><RevitAddIns><AddIn Type="Application"><Name>SectionCheck native update acceptance</Name><Assembly>'+[Security.SecurityElement]::Escape($driver)+'</Assembly><AddInId>2732D231-97C5-4145-98B9-D0D83F2290DA</AddInId><FullClassName>UpdateNativeAcceptance.Driver</FullClassName><VendorId>GMEX</VendorId><VendorDescription>GMEX</VendorDescription></AddIn></RevitAddIns>'
[IO.File]::WriteAllText((Join-Path $AddinsRoot 'SectionCheck.NativeAcceptance.addin'),$manifest,[Text.UTF8Encoding]::new($false))
Start-Process -FilePath (Join-Path $RevitPath 'Revit.exe') -WindowStyle Hidden -PassThru | Select-Object Id,ProcessName
Write-Output ('Results: '+$output)
