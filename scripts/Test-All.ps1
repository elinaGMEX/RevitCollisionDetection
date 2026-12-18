param([string]$RevitPath='C:/Program Files/Autodesk/Revit 2023',[string]$Archive,[string]$UpdateArchive)
$ErrorActionPreference='Stop'
$names=@('AdditionalSelection','AuditRegression','ComparisonSelection','Coordination','ExclusionUx','FilterLayout','HeatingClassification','HistoryAndExclusions','PersistenceAndWindow','PipeDiameterFilter','Presentation','ProjectExclusions','RequiredSources','ResultPaneAndBasement','ReviewRegression','SectionSelection','SignatureStability','Updates','UxRelease','WindowLayout')
$results=New-Object System.Collections.Generic.List[object]
foreach($name in $names){
 $script=Join-Path $PSScriptRoot ("Test-"+$name+".ps1")
 $parameters=@{};if((Get-Command $script).Parameters.ContainsKey('RevitPath')){$parameters.RevitPath=$RevitPath}
 & $script @parameters
 $results.Add([pscustomobject]@{Suite=$name;Passed=$true})
}
if($Archive){& (Join-Path $PSScriptRoot 'Test-Package.ps1') -Archive $Archive
 & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'Test-Installers.ps1') -Archive ([IO.Path]::GetFullPath($Archive))
 if($LASTEXITCODE -ne 0){throw 'Windows PowerShell installer regression failed'}
}
if($UpdateArchive){& (Join-Path $PSScriptRoot 'Test-UpdateInstaller.ps1') -Archive $UpdateArchive}

$repo=Split-Path $PSScriptRoot -Parent
$summary=Join-Path $repo '.build/regression-summary.json'
[IO.File]::WriteAllText($summary,([ordered]@{Success=$true;Suites=$results;CompletedUtc=[DateTime]::UtcNow.ToString('o')}|ConvertTo-Json -Depth 5))
Write-Output ('Regression suites passed: '+$names.Count)