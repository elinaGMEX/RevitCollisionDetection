param([ValidateSet('DEV','RELEASE')][string]$Mode='DEV',[string]$FeedRoot,[string]$OutputRoot,[string]$BuildId,[string]$Changes='Обновление плагина',[string]$NativeAcceptanceFile,[string]$RevitPath='C:\Program Files\Autodesk\Revit 2023')
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
if(!$OutputRoot){$OutputRoot=Join-Path $repo ('dist\updates\'+$Mode)}
if(!$FeedRoot){$FeedRoot=Join-Path $repo ('.build\updates-feed\'+$Mode)}
$sourceFingerprint=& (Join-Path $PSScriptRoot 'Get-SourceFingerprint.ps1')
if($Mode -eq 'RELEASE'){
 if(!$NativeAcceptanceFile){throw 'RELEASE requires a successful five-version native Revit acceptance record.'}
 $proof=Get-Content -LiteralPath $NativeAcceptanceFile -Raw | ConvertFrom-Json
 if(!$proof.Success -or @($proof.Versions).Count -lt 5 -or @($proof.RuntimeHashes | Select-Object -Unique).Count -lt 5 -or $proof.SourceFingerprint -ne $sourceFingerprint){throw 'Native acceptance is incomplete or belongs to different source code.'}
}
& (Join-Path $PSScriptRoot 'Test-Updates.ps1') | Out-Host
$folder=& (Join-Path $PSScriptRoot 'Build-Update.ps1') -Channel $Mode -FeedRoot $FeedRoot -BuildId $BuildId -Changes $Changes -RevitPath $RevitPath
if((& (Join-Path $PSScriptRoot 'Get-SourceFingerprint.ps1')) -ne $sourceFingerprint){throw 'Source changed during build; publish again from one snapshot.'}
New-Item -ItemType Directory -Path $OutputRoot -Force | Out-Null
$id=Split-Path $folder -Leaf
$archive=Join-Path $OutputRoot ($id+'.zip')
Copy-Item -LiteralPath ($folder+'.zip') -Destination $archive
& (Join-Path $PSScriptRoot 'Test-UpdateInstaller.ps1') -Archive $archive | Out-Host
$setup=Join-Path $OutputRoot ($id+'-Setup.exe')
& (Join-Path $PSScriptRoot 'Build-UpdateSetup.ps1') -Archive $archive -OutputPath $setup | Out-Host
$metadata=[ordered]@{Channel=$Mode;Id=$id;SourceFingerprint=$sourceFingerprint;ArchiveSha256=(Get-FileHash -LiteralPath $archive).Hash;SetupSha256=(Get-FileHash -LiteralPath $setup).Hash;NativeAcceptanceSha256=if($NativeAcceptanceFile){(Get-FileHash -LiteralPath $NativeAcceptanceFile).Hash}else{$null}}
$metadata | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $OutputRoot ($id+'-delivery.json')) -Encoding utf8
$setup
