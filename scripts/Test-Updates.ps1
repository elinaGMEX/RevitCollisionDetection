$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$folder=Join-Path $repo ('.build\update-tests\'+[Guid]::NewGuid().ToString('N'))
$feed=Join-Path $folder 'feed'
New-Item -ItemType Directory -Path $feed -Force | Out-Null
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
foreach($index in 1..11){
 $id='v'+$index
 $version=Join-Path $feed $id
 New-Item -ItemType Directory -Path $version -Force | Out-Null
 $code='[assembly:System.Reflection.AssemblyVersion("0.1.18.'+$index+'")] namespace SectionCheck { public static class RuntimeEntry { static int resources;static bool busy; public static string Probe(){return "'+$id+'";}public static string Execute(){return "code-'+$id+'";}public static bool Busy(){return busy;}public static void SetBusy(bool value){busy=value;}public static void Open(object app,string settings){resources=1;}public static string Diagnostics(){return "fixture";}public static void Configure(System.Action callback){if(Probe()=="v9")throw new System.Exception("Injected configure failure");}public static int Resources(){return resources;}public static void Stop(){resources=0;} } }'
 $source=Join-Path $version 'Fixture.cs'
 [IO.File]::WriteAllText($source,$code)
 & $compiler /nologo /target:library ('/out:'+(Join-Path $version ('SectionCheck.Runtime.'+$id+'.dll'))) $source
 if($LASTEXITCODE -ne 0){throw 'Fixture compilation failed'}
}
$runner=Join-Path $folder 'UpdateLifecycleTests.exe'
& $compiler /nologo /target:exe /define:UPDATE_TESTS ('/out:'+$runner) /reference:System.Core.dll /reference:System.Web.Extensions.dll (Join-Path $repo 'src\SectionCheck.Loader\UpdateCore.cs') (Join-Path $repo 'tests\UpdateLifecycleTests.cs')
if($LASTEXITCODE -ne 0){throw 'Update tests compilation failed'}
& $runner $feed (Join-Path $folder 'installed')
if($LASTEXITCODE -ne 0){throw 'Update tests failed'}
