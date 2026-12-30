param([string]$Version="0.2.1",[string]$PublicKey="")
$ErrorActionPreference='Stop'
Set-Location "$PSScriptRoot/.."
if($Version -notmatch '^\d+\.\d+\.\d+$'){throw 'Invalid version'}
$sdk=if(Test-Path ../tools/dotnet-10.0.405){(Resolve-Path ../tools/dotnet-10.0.405).Path}else{Split-Path (Get-Command dotnet.exe).Source}
$env:DOTNET_CLI_HOME="$pwd/.local"
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$framework="$env:windir/Microsoft.NET/Framework64/v4.0.30319"
$target="$pwd/dist/$Version"
if(!(Test-Path "$target/fixtures/TestProduct.exe")){throw 'Missing build'}
$out="$pwd/dist/install-$Version"
New-Item $out -ItemType Directory -Force|Out-Null
$stream=[IO.File]::Create("$out/release.zip")
$zip=[IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Create)
function Include-LauncherEntry($file,$name){
 $item=[IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$file,$name.Replace('\','/'),[IO.Compression.CompressionLevel]::Fastest)
}
try{
 foreach($component in 'host/fxr/10.0.16','shared/Microsoft.NETCore.App/10.0.16','shared/Microsoft.AspNetCore.App/10.0.16','shared/Microsoft.WindowsDesktop.App/10.0.16'){
 Get-ChildItem "$sdk/$component" -File -Recurse|ForEach-Object {Include-LauncherEntry $_.FullName ('runtime/'+[IO.Path]::GetRelativePath($sdk,$_.FullName))}
 }
 foreach($license in 'LICENSE.txt','ThirdPartyNotices.txt'){Include-LauncherEntry "$sdk/$license" "runtime/$license"}
 foreach($prefix in '','fixtures/'){
 $stem=if($prefix){'TestProduct'}else{'PictureLauncher'}
 foreach($ext in '.exe','.dll','.runtimeconfig.json','.deps.json'){Include-LauncherEntry "$target/$prefix$stem$ext" "$prefix$stem$ext"}
 }
 Include-LauncherEntry "$target/Picture.Core.dll" 'Picture.Core.dll'
}finally{$zip.Dispose();$stream.Dispose()}
if($PublicKey -and $PublicKey -notmatch '^<RSAKeyValue><Modulus>[a-zA-Z0-9+/=]+</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>$'){throw 'public RSA modulus expected'}
$hash=(Get-FileHash "$out/release.zip").Hash
"static class Build { public const string Version=""$Version""; public const string Digest=""$hash""; public const string PublicKey=""$PublicKey""; }"|Set-Content "$out/Build.cs"
$refs='mscorlib','System','System.Core','System.Windows.Forms','System.IO.Compression','System.IO.Compression.FileSystem','Microsoft.CSharp'|ForEach-Object {"/r:$framework/$_.dll"}
foreach($name in 'Launcher','Setup'){
 $resources=if($name -eq 'Setup'){@("/resource:$out/release.zip,payload","/resource:$out/Launcher.exe,host")}else{@()}
 & "$sdk/dotnet.exe" "$sdk/sdk/10.0.405/Roslyn/bincore/csc.dll" /nologo /target:winexe /platform:x64 /optimize+ /deterministic /nostdlib @refs @resources "/out:$out/$name.exe" "$out/Build.cs" Windows/Installer.cs Windows/Updates.cs
 if($LASTEXITCODE){throw "Compiler $name"}
}
(Get-FileHash "$out/Setup.exe").Hash+"  Setup.exe"|Set-Content "$out/Setup.sha256" -Encoding ascii
(Get-Item "$out/Setup.exe").Length
