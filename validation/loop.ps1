param([string]$Mode='--test')
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$env:DOTNET_ROOT = "$root\.sdk"
$env:DOTNET_CLI_HOME = "$root\.build"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$dotnet = "$env:DOTNET_ROOT\dotnet.exe"
# Exercise the same receiver, stage callbacks and transfer code as the desktop.
& $dotnet build "$PSScriptRoot\ui\UiSmoke.csproj" -c Release -p:RestoreConfigFile="$root\Desktop\NuGet.Config" -p:UseSharedCompilation=false --nologo
if ($LASTEXITCODE) { exit $LASTEXITCODE }
& $dotnet "$PSScriptRoot\ui\bin\Release\net10.0-windows\UiSmoke.dll" --loopback $root
exit $LASTEXITCODE
