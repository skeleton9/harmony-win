# Isolated loopback sender only. Neither the pinned source nor the installed app is modified.
param([switch]$Unmarked)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/..").Path
$env:DOTNET_ROOT="$root\.sdk"
$env:DOTNET_CLI_HOME="$root\.build"
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$dotnet="$env:DOTNET_ROOT\dotnet.exe"
$variant=if ($Unmarked) { 'apple-loop-unmarked' } else { 'apple-loop' }
$work=(New-Item -ItemType Directory -Force "$root\.build\$variant").FullName
$core="$root\upstream\src\LumiShare.Core"
$desktop="$root\Desktop"
@"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0-windows</TargetFramework>
    <OutputType>Exe</OutputType>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <RestoreSources>.</RestoreSources>
    <HarmonyWinSenderSource>$work\ShareSender.cs</HarmonyWinSenderSource>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="$core\DeviceIdentity.cs;$core\Network\*.cs;$core\Protocol\*.cs;$core\Transfer\*.cs"
             Exclude="$core\Transfer\ShareSender.cs;$core\Transfer\ShareProtocol.cs" />
    <Compile Include="$desktop\AppleReceive.cs;$desktop\TransferService.cs;$desktop\SendCompletion.cs;$desktop\ReceiverStages.cs;$desktop\InboxLocation.cs;$desktop\LanDiscovery.cs;$PSScriptRoot\Loopback.cs" />
    <Reference Include="BouncyCastle.Cryptography"><HintPath>$root\.bc\lib\net6.0\BouncyCastle.Cryptography.dll</HintPath></Reference>
  </ItemGroup>
  <Import Project="$root\build\ReceiverStages.targets" />
  <Import Project="$root\build\SenderCompletion.targets" />
</Project>
"@ | Set-Content -LiteralPath "$work\Check.csproj" -Encoding utf8
'await HarmonyWin.Desktop.Loopback.Run(args.Single());' | Set-Content -LiteralPath "$work\Main.cs" -Encoding utf8
function Edit-TestSender([string]$source,[string]$old,[string]$updated) {
    $old=$old.Replace([string][char]13,'')
    if ($source.IndexOf($old) -lt 0 -or $source.IndexOf($old) -ne $source.LastIndexOf($old)) {
        throw "Review test sender source, expected one anchor for $old"
    }
    $source.Replace($old,$updated)
}
$protocol=[IO.File]::ReadAllText("$core\Transfer\ShareProtocol.cs")
if (-not $Unmarked) {
    $protocol=Edit-TestSender $protocol '"PKG_NAME":"{{PackageName}}","SRC_BUS_NAME"' '"PKG_NAME" : "com.huawei.nearby","SRC_BUS_NAME"'
}
$protocol | Set-Content -LiteralPath "$work\ShareProtocol.cs" -Encoding utf8
$sender=[IO.File]::ReadAllText("$core\Transfer\ShareSender.cs").Replace([string][char]13,'')
if ($Unmarked) {
    $address='await SendEncryptedAsync(ShareProtocol.NetInfoOffer(localIp), ct).ConfigureAwait(false);
            await SendEncryptedAsync(ShareProtocol.LogicalAddress(localIp), ct).ConfigureAwait(false);'
    $sender=Edit-TestSender $sender $address ($address + [Environment]::NewLine +
        '            await SendEncryptedAsync(ShareProtocol.Command("testKeepAlive"), ct).ConfigureAwait(false);')
}
# Force the receiver to start metadata exchange by disabling the test sender's fallback.
$sender=Edit-TestSender $sender 'if (_peerApple) await SendMetaAsync(ct).ConfigureAwait(false);' 'if (!_peerApple || peer.Ip != "127.0.0.1") throw new InvalidOperationException("Test must stay local");'
$sender=Edit-TestSender $sender 'await SendP2PRequestAsync(localIp, ct).ConfigureAwait(false);
                    p2pSent = true;' 'throw new TimeoutException("No receiver-initiated metadata exchange");'
if ($Unmarked) {
    # Petal issued a second preview request 21 ms after the first one.
    $request='await SendChannelAsync(new ChannelHeader(Wire.ChannelBytes, 16, RandomU64(), 0, 0),
            Encoding.UTF8.GetBytes(json + "\0"), ct).ConfigureAwait(false);'
    $sender=Edit-TestSender $sender $request ($request + [Environment]::NewLine +
        '        await Task.Delay(21, ct).ConfigureAwait(false);' + [Environment]::NewLine + '        ' + $request)
}
$sender | Set-Content -LiteralPath "$work\ShareSender.cs" -Encoding utf8
& $dotnet build "$work\Check.csproj" -c Release "-p:RestoreConfigFile=$desktop\NuGet.Config" -p:UseSharedCompilation=false --nologo
if ($LASTEXITCODE) { throw 'Failed to compile simulated sender.' }
$previous=$env:HARMONYWIN_TEST_TRACE
try {
    $env:HARMONYWIN_TEST_TRACE=if ($Unmarked) { 'unmarked' } else { '1' }
    & $dotnet "$work\bin\Release\net10.0-windows\Check.dll" $root
    if ($LASTEXITCODE) { throw 'Apple metadata loopback failed.' }
} finally {
    $env:HARMONYWIN_TEST_TRACE=$previous
}
