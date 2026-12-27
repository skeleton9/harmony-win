# Standalone offline build with its own project, obj and bin. No socket is opened.
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$env:DOTNET_ROOT = Join-Path $root '.sdk'
$env:DOTNET_CLI_HOME = Join-Path $root '.build'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$work = (New-Item -ItemType Directory -Force (Join-Path $root 'Desktop/obj/receiver-check')).FullName
$project = Join-Path $work 'Check.csproj'
@"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <RestoreSources>.</RestoreSources>
    <EnableDefaultCompileItems>false</EnableDefaultCompileItems>
    <ReceiverInteropForCheck>$work/obj/Interop.cs</ReceiverInteropForCheck>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="../../../upstream/src/LumiShare.Core/DeviceIdentity.cs;../../../upstream/src/LumiShare.Core/Network/*.cs;../../../upstream/src/LumiShare.Core/Transfer/*.cs;../../../upstream/src/LumiShare.Core/Protocol/*.cs" />
    <Compile Include="../../ReceiverStages.cs;../../AppleReceive.cs;Check.cs" />
    <Reference Include="BouncyCastle.Cryptography"><HintPath>../../../.bc/lib/net6.0/BouncyCastle.Cryptography.dll</HintPath></Reference>
  </ItemGroup>
  <Import Project="../../../build/ReceiverStages.targets" />
</Project>
"@ | Set-Content -LiteralPath $project -Encoding ascii
@"
using LumiShare.Core.Transfer;
namespace HarmonyWin.Desktop;
internal static class Check
{
    public static void Wire(ShareReceiver receiver, Action<string,ReceiverStage> handler)
    {
        receiver.StageReached += handler;
        receiver.StageReached -= handler;
    }
}
"@ | Set-Content -LiteralPath "$work/Check.cs" -Encoding ascii

& "$env:DOTNET_ROOT/dotnet.exe" build $project -p:UseSharedCompilation=false "-p:RestoreConfigFile=$root/Desktop/NuGet.Config" --nologo
if ($LASTEXITCODE) { throw 'Isolated event compile failed.' }

$original = [IO.File]::ReadAllText("$work/obj/Interop.cs")
$generated = [IO.File]::ReadAllText("$work/obj/Debug/net10.0/ReceiverStages/ShareReceiver.cs")
$events = '(?m)^ +(?:if \(i == 0\) )?EmitStage\([^\r\n]+;\r?\n'
$stages = [regex]::Matches($generated, 'global::HarmonyWin\.Desktop\.ReceiverStage\.(\w+)')
if (($stages | ForEach-Object { $_.Groups[1].Value }) -join ',' -ne 'TcpAccepted,FirstFrame,ShareOpening,FileOffer,ClosedEmpty,ClosedWithData') {
    throw 'Milestones must be present once and in order.'
}
$restored = $generated -replace $events, ''
$restored = $restored -replace '(?ms)^    internal event Action<string, global::HarmonyWin\.Desktop\.ReceiverStage>\? StageReached;.*?^    \}\r?\n', ''
if (![string]::Equals($original, $restored, [StringComparison]::Ordinal)) {
    throw 'The generated receiver differs from the adapted receiver outside the diagnostic additions.'
}
Write-Output 'PASS: ordered instance milestones. Restored receiver matches the adapted source.'
