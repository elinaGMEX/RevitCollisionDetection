param([switch]$Check)
$ErrorActionPreference='Stop'
$mode=if($Check){'check'}else{'format'}
dotnet tool run csharpier $mode src tests
if($LASTEXITCODE -ne 0){throw 'CSharpier failed'}
