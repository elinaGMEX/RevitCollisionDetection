param([Parameter(Mandatory=$true)][string]$Archive)
$ErrorActionPreference='Stop'
if($PSVersionTable.PSVersion.Major -ne 5){throw 'Run this check using Windows PowerShell 5.1 (powershell.exe).'}
$archivePath=[IO.Path]::GetFullPath($Archive)
$temporaryBase=[IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$testRoot=Join-Path $temporaryBase ('RevitCollisionDetection-install-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $testRoot | Out-Null
try{
 $extracted=Join-Path $testRoot 'archive'
 Expand-Archive -LiteralPath $archivePath -DestinationPath $extracted
 $installers=@(Get-ChildItem -LiteralPath $extracted -Filter 'Install.ps1' -File -Recurse)
 if($installers.Count -ne 1){throw 'Expected exactly one installer.'}
 $install=$installers[0].FullName
 $uninstall=Join-Path $installers[0].DirectoryName 'Uninstall.ps1'
 foreach($script in @($install,$uninstall)){
  $bytes=[IO.File]::ReadAllBytes($script)
  if($bytes.Length -lt 3 -or $bytes[0] -ne 239 -or $bytes[1] -ne 187 -or $bytes[2] -ne 191){throw ('Missing UTF-8 BOM: '+$script)}
  $tokens=$null;$parseErrors=$null
  [void][System.Management.Automation.Language.Parser]::ParseFile($script,[ref]$tokens,[ref]$parseErrors)
  if($parseErrors.Count){throw ('Windows PowerShell 5.1 parser rejected '+$script+': '+($parseErrors.Message -join '; '))}
 }
 $addins=Join-Path $testRoot 'isolated addins/2023'
 & $install -AddinsRoot $addins
 $dll=Join-Path $addins 'SectionCheck/SectionCheck.dll'
 $settings=Join-Path $addins 'SectionCheck/settings.json'
 $manifest=Join-Path $addins 'SectionCheck.addin'
 if(!(Test-Path -LiteralPath $dll) -or !(Test-Path -LiteralPath $settings)){throw 'Fresh install did not create the expected files.'}
 $xml=[xml][IO.File]::ReadAllText($manifest)
 if($xml.RevitAddIns.AddIn.FullClassName -ne 'SectionCheck.App' -or $xml.RevitAddIns.AddIn.Name -ne 'Проверка пересечений в секции'){throw 'Manifest class or Russian title is invalid.'}
 if($xml.RevitAddIns.AddIn.Assembly -ne $dll){throw 'Manifest points at a different DLL.'}
 $expectedHash=(Get-FileHash -LiteralPath (Join-Path $installers[0].DirectoryName 'SectionCheck.dll')).Hash
 if((Get-FileHash -LiteralPath $dll).Hash -ne $expectedHash){throw 'Installed DLL differs from the packaged one.'}
 $config=[IO.File]::ReadAllText($settings)|ConvertFrom-Json
 $config|Add-Member -NotePropertyName InstallerVerification -NotePropertyValue 'must be preserved'
 [IO.File]::WriteAllText($settings,($config|ConvertTo-Json -Depth 20),[Text.UTF8Encoding]::new($false))
 $settingsHash=(Get-FileHash -LiteralPath $settings).Hash
 & $install -AddinsRoot $addins
 if((Get-FileHash -LiteralPath $settings).Hash -ne $settingsHash){throw 'Reinstall overwrote existing settings.'}
 & $uninstall -AddinsRoot $addins
 if((Test-Path -LiteralPath $dll) -or (Test-Path -LiteralPath $manifest)){throw 'Uninstall did not remove the plugin DLL and manifest.'}
 if(!(Test-Path -LiteralPath $settings) -or (Get-FileHash -LiteralPath $settings).Hash -ne $settingsHash){throw 'Uninstall did not preserve settings.'}
 Write-Host ('Windows PowerShell '+$PSVersionTable.PSVersion+': parsing, install, reinstall and uninstall passed.')
}finally{
 $resolvedRoot=[IO.Path]::GetFullPath($testRoot)
 if(!$resolvedRoot.StartsWith($temporaryBase,[StringComparison]::OrdinalIgnoreCase) -or ![IO.Path]::GetFileName($resolvedRoot).StartsWith('RevitCollisionDetection-install-')){throw 'Refusing cleanup outside the isolated installer test directory.'}
 if(Test-Path -LiteralPath $resolvedRoot){Remove-Item -LiteralPath $resolvedRoot -Recurse -Force}
}
