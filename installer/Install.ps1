param([string]$AddinsRoot=(Join-Path $env:APPDATA 'Autodesk\Revit\Addins\2023'))
$ErrorActionPreference='Stop'
$base=[IO.Path]::GetFullPath($AddinsRoot)
$target=[IO.Path]::GetFullPath((Join-Path $base 'SectionCheck'))
if([IO.Path]::GetDirectoryName($target) -ne $base){throw 'Недопустимый путь установки'}
New-Item -ItemType Directory -Path $target -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'SectionCheck.dll') -Destination (Join-Path $target 'SectionCheck.dll') -Force
$config=Join-Path $target 'settings.json'
if(!(Test-Path -LiteralPath $config)){Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'settings.json') -Destination $config}
$assembly=[Security.SecurityElement]::Escape((Join-Path $target 'SectionCheck.dll'))
$manifest=@"
<?xml version="1.0" encoding="utf-8"?>
<RevitAddIns>
  <AddIn Type="Application">
    <Name>Проверка пересечений в секции</Name>
    <Assembly>$assembly</Assembly>
    <AddInId>507D20BF-836B-4DA7-BD95-D45149E4A0C2</AddInId>
    <FullClassName>SectionCheck.App</FullClassName>
    <VendorId>ELNA</VendorId>
    <VendorDescription>Проверка секции — автономный Revit Add-in</VendorDescription>
  </AddIn>
</RevitAddIns>
"@
[IO.File]::WriteAllText((Join-Path $base 'SectionCheck.addin'),$manifest,[Text.UTF8Encoding]::new($false))
Get-ChildItem -LiteralPath $target -File | Unblock-File
Write-Host 'Установлено для текущего пользователя. Перезапустите Revit 2023.'
Write-Host 'Вкладка Надстройки / Add-Ins → Проверка пересечений в секции.'
