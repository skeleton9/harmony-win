param([string]$Out='app')
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$env:DOTNET_CLI_HOME="$PSScriptRoot\.build"
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_NOLOGO='1'
$env:DOTNET_ROOT="$PSScriptRoot\.sdk"
& .\.sdk\dotnet.exe publish .\Desktop\HarmonyWin.csproj -c Release -o $Out -p:RestoreConfigFile="$PSScriptRoot\Desktop\NuGet.Config" -p:UseSharedCompilation=false --nologo
if($LASTEXITCODE){exit $LASTEXITCODE}
