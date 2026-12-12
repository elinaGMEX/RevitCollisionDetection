param([string]$AddinsRoot=(Join-Path $env:APPDATA 'Autodesk\Revit\Addins\2023'))
$ErrorActionPreference='Stop'
$base=[IO.Path]::GetFullPath($AddinsRoot)
$target=[IO.Path]::GetFullPath((Join-Path $base 'SectionCheck'))
if([IO.Path]::GetDirectoryName($target) -ne $base -or [IO.Path]::GetFileName($target) -ne 'SectionCheck'){throw 'Недопустимый путь удаления'}
$manifest=Join-Path $base 'SectionCheck.addin'
if(Test-Path -LiteralPath $manifest){Remove-Item -LiteralPath $manifest}
# Настройки, исключения и отчёты сохраняются. Удаляется только DLL нашего плагина.
$dll=Join-Path $target 'SectionCheck.dll'
if(Test-Path -LiteralPath $dll){Remove-Item -LiteralPath $dll}
Write-Host 'Плагин отключён. Настройки и отчёты сохранены. Перезапустите Revit.'
