$ErrorActionPreference='Stop'
Set-Location "$PSScriptRoot/.."
$root=Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs/PaulsPictureLauncher'
$menu=Join-Path ([Environment]::GetFolderPath("Programs")) "Paul’s Picture Launcher.lnk"
$desk=Join-Path ([Environment]::GetFolderPath("DesktopDirectory")) "Paul’s Picture Launcher.lnk"
$key='HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\PaulsPictureLauncher'
$hostExe="$root/Launcher.exe"
$work=New-Item -ItemType Directory "checks/lifecycle-$([guid]::NewGuid().ToString('N'))"
$log="$work/qa.txt"
function Assert-LauncherTest($condition,$text){
 if(!$condition){throw $text};"PASS $text"|Tee-Object -FilePath $log -Append
}
function Invoke-LauncherTest($file,$arguments,$expected=0){
 $process=Start-Process -FilePath $file -ArgumentList $arguments -WindowStyle Hidden -WorkingDirectory $work.FullName -PassThru -RedirectStandardError "$work/err.txt"
 if(!$process.WaitForExit(60000)){throw 'timeout'}
 if($process.ExitCode -ne $expected){Get-Content "$work/err.txt" -First 2;throw "Exit $($process.ExitCode)"}
}
function Test-LauncherVersion($version){
 Assert-LauncherTest (((Get-ItemProperty $key).DisplayVersion -eq $version) -and ((Get-Content "$root/active") -eq $version)) "Windows registration and activation $version"
 $shell=New-Object -ComObject WScript.Shell
 foreach($file in $menu,$desk){
 Assert-LauncherTest ($shell.CreateShortcut($file).TargetPath -eq [IO.Path]::GetFullPath($hostExe)) 'shortcut target'
 }
 Invoke-LauncherTest $hostExe '--qa'
}
foreach($entry in $root,$menu,$desk,$key){if(Test-Path -LiteralPath $entry){throw 'Existing installation or link; stop'}}
foreach($version in '0.2.0','0.2.1'){
 $folder="dist/install-$version"
 Assert-LauncherTest ((Get-FileHash "$folder/Setup.exe").Hash -eq ((Get-Content "$folder/Setup.sha256") -split ' ')[0]) "Setup digest $version"
}
$env:DOTNET_ROOT_X64='X:\NoRuntime'
$env:DOTNET_ROOT='X:\NoRuntime'
Invoke-LauncherTest ./dist/install-0.2.0/Setup.exe '--qa'
Test-LauncherVersion '0.2.0'
Invoke-LauncherTest ./dist/install-0.2.1/Setup.exe '--qa --fault' 1
Test-LauncherVersion '0.2.0'
$probe="$root/v0.2.1/fixtures/TestProduct.runtimeconfig.json"
$original=[IO.File]::ReadAllBytes($probe)
try{
 [IO.File]::WriteAllText($probe,'{}')
 Invoke-LauncherTest ./dist/install-0.2.1/Setup.exe '--qa' 1
 Assert-LauncherTest ((Get-Content "$root/active") -eq '0.2.0') 'damaged staging blocked'
}finally{[IO.File]::WriteAllBytes($probe,$original)}
$feed=Resolve-Path 'dist/install-0.2.1'
if((Test-Path "$feed/channel.txt") -and (Get-Content "$feed/provenance.txt") -notlike "Manual beta*"){
 $arg='--qa --check-feed "'+$feed.Path+'"'
 Invoke-LauncherTest $hostExe ('--qa --check-feed "'+$feed.Path+'/invalid"') 1
 Assert-LauncherTest ((Get-Content "$root/active") -eq '0.2.0') 'rejected invalid update signature'
 Invoke-LauncherTest $hostExe $arg
 Assert-LauncherTest ((Get-Content "$root/active") -eq '0.2.1') 'signed automatic update via offline feed'
 Invoke-LauncherTest $hostExe $arg 15
}else{Invoke-LauncherTest ./dist/install-0.2.1/Setup.exe '--qa'}
Test-LauncherVersion '0.2.1'
Assert-LauncherTest ((Get-FileHash $hostExe).Hash -eq (Get-FileHash ./dist/install-0.2.1/Launcher.exe).Hash) 'bootstrap updated'
Invoke-LauncherTest ./dist/install-0.2.0/Setup.exe '--qa' 1
Test-LauncherVersion '0.2.1'
$env:DOTNET_ROOT_X64="$root/v0.2.1/runtime"
Invoke-LauncherTest "$root/v0.2.1/PictureLauncher.exe" '--audit'
Assert-LauncherTest (Test-Path "$work/audit.txt") 'installed UI with isolated data'
$uninstall=(Get-ItemProperty $key).UninstallString
Assert-LauncherTest ($uninstall -eq ('"'+[IO.Path]::GetFullPath($hostExe)+'" --uninstall')) 'registered uninstall command'
Invoke-LauncherTest $hostExe '--uninstall --qa'
for($i=0;$i -lt 100 -and (Test-Path $root);$i++){Start-Sleep -Milliseconds 250}
foreach($entry in $key,$menu,$desk,$root){Assert-LauncherTest (!(Test-Path -LiteralPath $entry)) 'removed Windows component'}
$work.Name|Set-Content lifecycle.txt

