$ErrorActionPreference='Stop'
$iced="$env:USERPROFILE/.nuget/packages/iced/1.21.0/lib/netstandard2.1/Iced.dll"
[void][Reflection.Assembly]::LoadFrom($iced)
$source=Get-Content -Raw "$PSScriptRoot/../BugfixesAndQoL/src/VanillaPerformance/TribeMemberLookupCode.cs"
$source+=@"
public static class LookupBuild {
 public static string Generate(){
 var a=new Assembler(64);
 BugfixesAndQoL.VanillaPerformance.TribeMemberLookupCode.EmitLookup(a);
 var stream=new System.IO.MemoryStream();
 a.Assemble(new StreamCodeWriter(stream),0);
 return BitConverter.ToString(stream.ToArray());
 }}
"@
Add-Type -TypeDefinition $source -ReferencedAssemblies (@($iced)+(Get-ChildItem "$PSHOME/ref/*.dll").FullName)
$src=Get-Content "$PSScriptRoot/src/LocalInputSites.cs" -Raw
$body=[regex]::Match($src,'(?s)LookupCode=\{(.*?)\};').Groups[1].Value
$hex=([regex]::Matches($body,'0x([0-9A-F]{2})')|ForEach-Object {$_.Groups[1].Value}) -join '-'
if($hex -cne [LookupBuild]::Generate()){throw 'Standalone lookup differs from Modpack'}
Write-Host "PASS lookup body matches EmitLookup"
$test="$PSScriptRoot/../BugfixesAndQoL/tests/TribeMemberLookup.Tests/bin/TribeMemberLookup.Tests.exe"
& $test
if($LASTEXITCODE){throw 'Native equivalence test failed'}
