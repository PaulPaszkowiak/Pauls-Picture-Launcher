param([switch]$Release)
$ErrorActionPreference='Stop'
Set-Location "$PSScriptRoot/.."
$rsa=[Security.Cryptography.RSA]::Create(3072)
try{
 if($Release){
  $file="$pwd/.local/preview-release.dpapi"
  if(!(Test-Path $file)){throw 'Release key has not been configured'}
  $plain=[Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($file),$null,[Security.Cryptography.DataProtectionScope]::CurrentUser)
  try{$read=0;$rsa.ImportPkcs8PrivateKey($plain,[ref]$read);if($read -ne $plain.Length){throw "Key length"}}finally{[array]::Clear($plain)}
 }
 $public=$rsa.ToXmlString($false)
 if($Release){[IO.File]::WriteAllText("$pwd/Windows/ReleasePublic.xml",$public)}
 if(!$Release){./Windows/Pack.ps1 '0.2.0' $public}
 ./Windows/Pack.ps1 '0.2.1' $public
 $dir="$pwd/dist/install-0.2.1"
 $digest=(Get-FileHash "$dir/Setup.exe").Hash
 $len=(Get-Item "$dir/Setup.exe").Length
 $until=[DateTimeOffset]::UtcNow.AddDays(90).ToUnixTimeSeconds()
 $body="pp-launcher-preview|0.2.1|$len|$digest|$until"
 $sig=$rsa.SignData([Text.Encoding]::ASCII.GetBytes($body),[Security.Cryptography.HashAlgorithmName]::SHA256,[Security.Cryptography.RSASignaturePadding]::Pkcs1)
 $feed=$body+([char]10)+[Convert]::ToBase64String($sig)
 [IO.File]::WriteAllText("$dir/channel.txt",$feed,[Text.Encoding]::ASCII)
 New-Item "$dir/invalid" -ItemType Directory -Force|Out-Null
 [IO.File]::WriteAllText("$dir/invalid/channel.txt",$feed.Replace('0.2.1','0.3.0'),[Text.Encoding]::ASCII)
 if(!$Release){'Test channel only, ephemeral key'|Set-Content "$dir/provenance.txt"}else{'Release channel'|Set-Content "$dir/provenance.txt"}
}finally{$rsa.Dispose()}

