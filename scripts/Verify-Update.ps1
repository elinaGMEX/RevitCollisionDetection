param([Parameter(Mandatory=$true)][string]$Folder)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$bin=Join-Path $repo '.build/manifest-verification'
New-Item -ItemType Directory -Path $bin -Force | Out-Null
$source=Join-Path $bin 'Verify.cs'
@"
using System;using System.IO;using SectionCheck.Updates;
class Verify {
 static int Main(string[] args){try{
  var m=UpdateJson.Read<UpdateManifest>(Path.Combine(args[0],"update.json"));
  UpdateStore.Validate(m);UpdateTrust.Verify(m,true);
  foreach(var entry in new[]{Tuple.Create(m.RuntimeFile,m.Sha256),Tuple.Create("SectionCheck.Loader.dll",m.LoaderSha256),Tuple.Create("UpdateAssistant.exe",m.AssistantSha256)})
   if(!String.IsNullOrEmpty(entry.Item2)&&!String.Equals(UpdateJson.Hash(Path.Combine(args[0],entry.Item1)),entry.Item2,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Payload hash mismatch: "+entry.Item1);
  Console.WriteLine("Verified publisher signature and payload: "+m.Id);return 0;
 }catch(Exception ex){Console.Error.WriteLine(ex.Message);return 1;}}
}
"@ | Set-Content -LiteralPath $source -Encoding UTF8
$compiler=Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
$runner=Join-Path $bin 'Verify.exe'
& $compiler /nologo /target:exe ("/out:"+$runner) /reference:System.Core.dll /reference:System.Web.Extensions.dll (Join-Path $repo 'src/SectionCheck.Loader/UpdateCore.cs') $source
if($LASTEXITCODE -ne 0){throw 'Manifest verifier compilation failed'}
& $runner ([IO.Path]::GetFullPath($Folder))
if($LASTEXITCODE -ne 0){throw 'Publisher signature or payload verification failed'}
