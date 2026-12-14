param([string]$RevitPath='C:\Program Files\Autodesk\Revit 2023')
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$source=Join-Path $repo 'src\SectionCheck.Loader'
$bin=Join-Path $repo '.build\loader'
New-Item -ItemType Directory -Path $bin -Force | Out-Null
$inputs=@(Get-ChildItem -LiteralPath $source -Filter '*.cs' -File) + @(Get-Item -LiteralPath (Join-Path $repo 'src\SectionCheck\RibbonAppearance.cs'),(Join-Path $repo 'src\SectionCheck\assets\icon.png'))
$stamp=($inputs | Sort-Object FullName | ForEach-Object {(Get-FileHash -LiteralPath $_.FullName).Hash}) -join ''
$stampPath=Join-Path $bin 'inputs.txt'
if((Test-Path -LiteralPath $stampPath) -and [IO.File]::ReadAllText($stampPath) -eq $stamp -and (Test-Path -LiteralPath (Join-Path $bin 'SectionCheck.Loader.dll')) -and (Test-Path -LiteralPath (Join-Path $bin 'UpdateAssistant.exe'))){return $bin}
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$wpf=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\WPF'
$refs=@('RevitAPI.dll','RevitAPIUI.dll','AdWindows.dll') | ForEach-Object {'/reference:'+(Join-Path $RevitPath $_)}
$framework=@('/reference:System.dll','/reference:System.Core.dll','/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll','/reference:System.Web.Extensions.dll','/reference:System.Xaml.dll')
foreach($name in @('PresentationCore.dll','PresentationFramework.dll','WindowsBase.dll')){$framework+=('/reference:'+(Join-Path $wpf $name))}
& $compiler /nologo /target:library /platform:x64 /optimize+ ('/out:'+(Join-Path $bin 'SectionCheck.Loader.dll')) $framework $refs ('/resource:'+(Join-Path $repo 'src\SectionCheck\assets\icon.png')+',SectionCheck.ButtonIcon.png') (Join-Path $source 'UpdateCore.cs') (Join-Path $source 'Loader.cs') (Join-Path $source 'UpdateWindow.cs') (Join-Path $source 'RibbonButtons.cs') (Join-Path $repo 'src\SectionCheck\RibbonAppearance.cs')
if($LASTEXITCODE -ne 0){throw 'Loader compilation failed'}
& $compiler /nologo /target:exe /platform:x64 /optimize+ ('/out:'+(Join-Path $bin 'UpdateAssistant.exe')) /reference:System.dll /reference:System.Core.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll /reference:System.IO.Compression.dll /reference:System.IO.Compression.FileSystem.dll (Join-Path $source 'UpdateCore.cs') (Join-Path $source 'UpdateAssistant.cs')
if($LASTEXITCODE -ne 0){throw 'Update assistant compilation failed'}
[IO.File]::WriteAllText($stampPath,$stamp)
$bin
