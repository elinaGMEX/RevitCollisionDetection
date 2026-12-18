param([string]$BuildId=('review-'+[DateTime]::UtcNow.ToString('yyyyMMddHHmmss')),[string]$RevitPath='C:/Program Files/Autodesk/Revit 2023')
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$runtime=& (Join-Path $PSScriptRoot 'Build-Update.ps1') -BuildId $BuildId -RevitPath $RevitPath
$folder=Join-Path $repo ('.build/native-review/'+$BuildId)
if(Test-Path -LiteralPath $folder){throw 'Use a new build ID for each native test'}
New-Item -ItemType Directory -Path $folder -Force | Out-Null
Copy-Item -LiteralPath (Join-Path $repo 'src/SectionCheck/settings.json') -Destination $folder
Copy-Item -LiteralPath (Join-Path $runtime ('SectionCheck.Runtime.'+$BuildId+'.dll')) -Destination $folder
[IO.File]::WriteAllText((Join-Path $folder 'source-fingerprint.txt'),(& (Join-Path $PSScriptRoot 'Get-SourceFingerprint.ps1')))
$versions=@($BuildId)
foreach($number in 2..5){$id=$BuildId+'-'+$number;& (Join-Path $PSScriptRoot 'Build-Update.ps1') -BuildId $id -RevitPath $RevitPath | Out-Host;$versions+=$id}
[IO.File]::WriteAllLines((Join-Path $folder 'versions.txt'),$versions)
[IO.File]::WriteAllText((Join-Path $folder 'feed.txt'),(Split-Path $runtime -Parent))
$compiler=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$core=Join-Path $folder ('SectionCheck.ReviewLoader.'+$BuildId+'.dll')
& $compiler /nologo /target:library /platform:x64 ('/out:'+$core) /reference:System.Core.dll /reference:System.Web.Extensions.dll (Join-Path $repo 'src/SectionCheck.Loader/UpdateCore.cs')
if($LASTEXITCODE -ne 0){throw 'Isolated loader compilation failed'}
& $compiler /nologo /target:library /platform:x64 ('/reference:'+$core) ('/out:'+(Join-Path $folder 'ReviewNativeAcceptance.dll')) /reference:System.Core.dll /reference:System.Web.Extensions.dll ('/reference:'+(Join-Path $runtime ('SectionCheck.Runtime.'+$BuildId+'.dll'))) ('/reference:'+(Join-Path $RevitPath 'RevitAPI.dll')) ('/reference:'+(Join-Path $RevitPath 'RevitAPIUI.dll')) (Join-Path $repo 'tests/NativeAudit/ReviewNativeAcceptance.cs')
if($LASTEXITCODE -ne 0){throw 'Native review driver compilation failed'}
[pscustomobject]@{Folder=$folder;Runtime=('SectionCheck.Runtime.'+$BuildId+'.dll');Driver=(Join-Path $folder 'ReviewNativeAcceptance.dll')}
