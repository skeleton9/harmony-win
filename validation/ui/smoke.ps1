$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot\..\..").Path
$env:DOTNET_CLI_HOME = "$root\.build"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_ROOT = "$root\.sdk"
$dotnet = "$env:DOTNET_ROOT\dotnet.exe"
& $dotnet build "$PSScriptRoot\UiSmoke.csproj" -c Release -p:RestoreConfigFile="$root\Desktop\NuGet.Config" -p:UseSharedCompilation=false --nologo
if ($LASTEXITCODE) { exit $LASTEXITCODE }
& $dotnet "$PSScriptRoot\bin\Release\net10.0-windows\UiSmoke.dll" "$root\validation\files"
exit $LASTEXITCODE
