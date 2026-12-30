$ErrorActionPreference='Stop'
Set-Location "$PSScriptRoot/.."
$dir='dist/install-0.2.0'
if((Get-FileHash "$dir/Setup.exe").Hash -ne ((Get-Content "$dir/Setup.sha256") -split ' ')[0]){throw 'SHA-256 mismatch'}
$zip=[IO.Compression.ZipFile]::OpenRead((Resolve-Path "$dir/release.zip"))
try{
 $files=[Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
 foreach($f in $zip.Entries){
  $n=$f.FullName
  if(!$files.Add($n) -or $n -match '(^/|\\|\.\.|:|\.pdb$|\.key$|\.dpapi$|\.log$|(^|/)session$|\.git/|settings\.json$|\.pem$)'){throw "Unexpected file $n"}
  if($n -match '^runtime/(host/fxr|shared/Microsoft\.(WindowsDesktop|AspNetCore|NETCore)\.App)/10\.0\.16/'){continue}
  if($n -in 'runtime/LICENSE.txt','runtime/ThirdPartyNotices.txt'){continue}
  if($n -notmatch '^(Picture\.Core\.dll|(PictureLauncher|fixtures/TestProduct)\.(dll|exe|deps\.json|runtimeconfig\.json))$'){throw "Unknown component $n"}
  $stream=$f.Open()
  try{$buf=[IO.MemoryStream]::new();$stream.CopyTo($buf);$data=$buf.ToArray()}finally{$stream.Dispose()}
  foreach($enc in [Text.Encoding]::UTF8,[Text.Encoding]::Unicode){
   $text=$enc.GetString($data)
   if($text.Contains($env:USERPROFILE) -or $text.Contains((Resolve-Path ../..).Path) -or $text -match 'BEGIN (RSA |EC )?PRIVATE KEY'){throw "Private build metadata $n"}
  }
 }
 if(!$files.Contains('runtime/LICENSE.txt') -or !$files.Contains('runtime/ThirdPartyNotices.txt')){throw 'License missing'}
 "PASS $($files.Count) unique entries, product allowlist and runtime notices"
}finally{$zip.Dispose()}

