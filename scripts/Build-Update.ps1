param([ValidateSet('DEV','RELEASE')][string]$Channel='DEV',[string]$BuildId,[string]$FeedRoot,[switch]$RequiresRestart,[string]$Changes='Обновление бизнес-логики',[string]$RevitPath='C:\Program Files\Autodesk\Revit 2023')
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
if(!$FeedRoot){$FeedRoot=Join-Path $repo ('.build\updates-feed\'+$Channel)}
if(!$BuildId){$BuildId=$Channel.ToLowerInvariant()+'-'+[DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fffffff')}
if($BuildId -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]{0,100}$'){throw 'Invalid build ID'}
$destination=Join-Path $FeedRoot $BuildId
if(Test-Path -LiteralPath $destination){throw 'A build ID cannot be reused'}
$loader=& (Join-Path $PSScriptRoot 'Build-Loader.ps1') -RevitPath $RevitPath
$temporary=Join-Path $repo ('.build\update-build\'+$BuildId+'-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temporary -Force | Out-Null
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$source=Join-Path $repo 'src\SectionCheck'
$name='SectionCheck.Runtime.'+$BuildId+'.dll'
$wpf=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\WPF'
$refs=@('RevitAPI.dll','RevitAPIUI.dll','AdWindows.dll') | ForEach-Object {'/reference:'+(Join-Path $RevitPath $_)}
$framework=@('/reference:System.dll','/reference:System.Core.dll','/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll','/reference:System.Web.Extensions.dll','/reference:System.Xaml.dll')
foreach($file in @('PresentationCore.dll','PresentationFramework.dll','WindowsBase.dll')){$framework+=('/reference:'+(Join-Path $wpf $file))}
& $compiler /nologo /target:library /platform:x64 /optimize+ ('/out:'+(Join-Path $temporary $name)) $framework $refs ('/resource:'+(Join-Path $source 'assets\icon.png')+',SectionCheck.ButtonIcon.png') ('/resource:'+(Join-Path $source 'joint-profiles.json')+',SectionCheck.JointProfiles.json') (Get-ChildItem -LiteralPath $source -Filter '*.cs' -File | ForEach-Object FullName)
if($LASTEXITCODE -ne 0){throw 'Runtime compilation failed'}
Copy-Item -LiteralPath (Join-Path $loader 'SectionCheck.Loader.dll'),(Join-Path $loader 'UpdateAssistant.exe'),(Join-Path $source 'settings.json') -Destination $temporary
$loaderHash=(Get-FileHash -LiteralPath (Join-Path $temporary 'SectionCheck.Loader.dll')).Hash
$previous=@(Get-ChildItem -LiteralPath $FeedRoot -Filter update.json -Recurse -ErrorAction SilentlyContinue | Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1)
if($previous.Count){$before=Get-Content -LiteralPath $previous[0].FullName -Raw | ConvertFrom-Json;if($before.LoaderSha256 -ne $loaderHash){$RequiresRestart=$true}}
$manifest=[ordered]@{SourceFingerprint=(& (Join-Path $PSScriptRoot 'Get-SourceFingerprint.ps1'));Id=$BuildId;Version=[Reflection.AssemblyName]::GetAssemblyName((Join-Path $temporary $name)).Version.ToString();Channel=$Channel;RuntimeFile=$name;Sha256=(Get-FileHash -LiteralPath (Join-Path $temporary $name)).Hash;LoaderApi=1;RequiresRestart=[bool]$RequiresRestart;LoaderSha256=$loaderHash;AssistantSha256=(Get-FileHash -LiteralPath (Join-Path $temporary 'UpdateAssistant.exe')).Hash;Changes=$Changes;CreatedUtc=[DateTime]::UtcNow.ToString('o')}
$keyPath=$env:SECTIONCHECK_SIGNING_KEY
if(!$keyPath){$keyPath=Join-Path $repo '.build/review-signing/private.xml'}
if(!(Test-Path -LiteralPath $keyPath)){throw 'Signing key missing. Set SECTIONCHECK_SIGNING_KEY to the private RSA XML key matching UpdateTrust.PublicKeyXml.'}


$payload=[object[]]@('1',$manifest.Id,$manifest.Version,$manifest.Channel,$manifest.RuntimeFile,$manifest.Sha256,$manifest.Changes,$manifest.CreatedUtc,$manifest.LoaderSha256,$manifest.AssistantSha256,$manifest.LoaderApi.ToString([Globalization.CultureInfo]::InvariantCulture),$manifest.RequiresRestart.ToString().ToLowerInvariant(),$manifest.SourceFingerprint)
$rsa=New-Object Security.Cryptography.RSACryptoServiceProvider
try{
 $rsa.FromXmlString([IO.File]::ReadAllText($keyPath))
 $manifest.Signature=[Convert]::ToBase64String($rsa.SignData([Text.Encoding]::UTF8.GetBytes((($payload | ForEach-Object {if($null -eq $_){'~'}else{[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes([string]$_))}}) -join "`n")),[Security.Cryptography.CryptoConfig]::MapNameToOID('SHA256')))
}finally{$rsa.Dispose()}
[IO.File]::WriteAllText((Join-Path $temporary 'update.json'),($manifest|ConvertTo-Json),[Text.UTF8Encoding]::new($false))
& (Join-Path $PSScriptRoot 'Verify-Update.ps1') -Folder $temporary | Out-Host
New-Item -ItemType Directory -Path $FeedRoot -Force | Out-Null
Move-Item -LiteralPath $temporary -Destination $destination
Compress-Archive -LiteralPath $destination -DestinationPath ($destination+'.zip')
$destination
