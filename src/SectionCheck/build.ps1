param([string]$RevitPath='C:\Program Files\Autodesk\Revit 2023')
$ErrorActionPreference='Stop'
$root=$PSScriptRoot
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if(!(Test-Path -LiteralPath (Join-Path $RevitPath 'RevitAPI.dll'))){throw 'Revit 2023 API не найден.'}
$bin=Join-Path $root 'release'
New-Item -ItemType Directory -Path $bin -Force | Out-Null
$source=Get-ChildItem -LiteralPath $root -Filter '*.cs' | ForEach-Object FullName
$refs=@('RevitAPI.dll','RevitAPIUI.dll','AdWindows.dll') | ForEach-Object { '/reference:'+(Join-Path $RevitPath $_) }
$wpf=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\WPF'
& $compiler /nologo /target:library /platform:x64 /optimize+ /warn:4 ('/out:'+(Join-Path $bin 'SectionCheck.dll')) /reference:System.dll /reference:System.Core.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll /reference:System.Xaml.dll ('/reference:'+(Join-Path $wpf 'PresentationCore.dll')) ('/reference:'+(Join-Path $wpf 'PresentationFramework.dll')) ('/reference:'+(Join-Path $wpf 'WindowsBase.dll')) ('/resource:'+(Join-Path $root 'assets/icon.png')+',SectionCheck.ButtonIcon.png') ('/resource:'+(Join-Path $root 'joint-profiles.json')+',SectionCheck.JointProfiles.json') $refs $source
if($LASTEXITCODE -ne 0){throw 'Ошибка компиляции'}
Write-Output (Join-Path $bin 'SectionCheck.dll')
