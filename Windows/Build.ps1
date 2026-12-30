param([string]$Version="0.2.1")
$ErrorActionPreference='Stop'
Set-Location "$PSScriptRoot/.."
$env:DOTNET_ROOT=if(Test-Path ../tools/dotnet-10.0.405){(Resolve-Path ../tools/dotnet-10.0.405).Path}else{Split-Path (Get-Command dotnet.exe).Source}
$env:DOTNET_CLI_HOME="$pwd/.local"
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
if($Version -notmatch '^\d+\.\d+\.\d+$'){throw 'version'}
$dest="$pwd/dist/$Version"
foreach($project in 'Desktop','Probe'){
 $dir=if($project -eq 'Probe'){"$dest/fixtures"}else{$dest}
 & "$env:DOTNET_ROOT/dotnet.exe" publish $project -c Release -o $dir --configfile NuGet.Config -p:Version=$Version -p:UseSharedCompilation=false -p:DebugType=None -v:q
 if($LASTEXITCODE){throw $project}
}
