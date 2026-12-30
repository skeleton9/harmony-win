# Isolated, loopback-only test. -Baseline checks the original v0.1.17 failure.
param([switch]$Baseline)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/..").Path
$env:DOTNET_ROOT="$root\.sdk"
$env:DOTNET_CLI_HOME="$root\.build"
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$dotnet="$env:DOTNET_ROOT\dotnet.exe"
$core="$root\upstream\src\LumiShare.Core"
$desktop="$root\Desktop"
$work=(New-Item -ItemType Directory "$root\.build\send-completion-$([guid]::NewGuid().ToString('N'))").FullName
function Edit-TestSource([string]$source,[string]$old,[string]$updated) {
    if ($source.IndexOf($old) -lt 0 -or $source.IndexOf($old) -ne $source.LastIndexOf($old)) {
        throw "Review test adapter, expected one anchor for $old"
    }
    $source.Replace($old,$updated)
}

# Redirect the normal receiver adapter to a private copy with loopback-only listeners.
$targets=[IO.File]::ReadAllText("$root\build\ReceiverStages.targets")
$targets=Edit-TestSource $targets '../upstream/src/LumiShare.Core/Transfer/ShareReceiver.cs' 'ShareReceiver.cs'
$targets | Set-Content "$work\ReceiverStages.targets" -Encoding utf8
$receiver=[IO.File]::ReadAllText("$core\Transfer\ShareReceiver.cs")
$receiver=$receiver.Replace('IPAddress.Any','IPAddress.Loopback').Replace('IPAddress.Parse(localIp)','IPAddress.Loopback')
$receiver=Edit-TestSource $receiver 'Wire.DfilePacket(6, 0, 0, transaction, IdsBytes(ids))' 'CompletionTest.DonePacket(transaction, IdsBytes(ids))'
$receiver=Edit-TestSource $receiver 'doneSent = true;' 'if (donePkt[0] == 9) { state.Fail("test abort"); return; }
            doneSent = true;'
[IO.File]::WriteAllText("$work\ShareReceiver.cs",$receiver.Replace([string][char]13,''))
$channel=[IO.File]::ReadAllText("$core\Transfer\TcpChannel.cs")
$channel=Edit-TestSource $channel 'await socket.ConnectAsync(' 'if (ip != "127.0.0.1") throw new InvalidOperationException("local test only");
            await socket.ConnectAsync('
$channel=Edit-TestSource $channel 'var sent = 0;' 'if (Label == "file#1" && await CompletionTest.SkipWrite(data, ct)) return;
        var sent = 0;'
$channel=Edit-TestSource $channel 'await ReadExactIntoAsync(data.AsMemory(8), timeout, ct).ConfigureAwait(false);' 'await ReadExactIntoAsync(data.AsMemory(8), timeout, ct).ConfigureAwait(false);
        if (Label == "file#1") CompletionTest.ReadFrame(data);'
$channel | Set-Content "$work\TcpChannel.cs" -Encoding utf8
$senderImport=''
if ($Baseline) {
    git -C $root show v0.1.17:Desktop/TransferService.cs | Set-Content "$work\TransferService.cs" -Encoding utf8
    if ($LASTEXITCODE) { throw 'Missing v0.1.17 baseline' }
    $service=''
    $defines='BASELINE'
} else {
    $service="$desktop\TransferService.cs;$desktop\SendCompletion.cs"
    $senderImport="<Import Project=""$root\build\SenderCompletion.targets"" />"
    $defines=''
}
@"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0-windows</TargetFramework>
    <OutputType>Exe</OutputType>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <RestoreSources>.</RestoreSources>
    <DefineConstants>$defines</DefineConstants>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="$core\DeviceIdentity.cs;$core\Network\*.cs;$core\Protocol\*.cs;$core\Transfer\*.cs"
             Exclude="$core\Transfer\TcpChannel.cs;$core\Transfer\ShareReceiver.cs" />
    <Compile Include="$desktop\AppleReceive.cs;$desktop\ReceiverStages.cs;$desktop\InboxLocation.cs;$desktop\LanDiscovery.cs;$PSScriptRoot\SendCompletionLoopback.cs;$service" />
    <Reference Include="BouncyCastle.Cryptography"><HintPath>$root\.bc\lib\net6.0\BouncyCastle.Cryptography.dll</HintPath></Reference>
  </ItemGroup>
  <Import Project="ReceiverStages.targets" />
  $senderImport
</Project>
"@ | Set-Content "$work\Check.csproj" -Encoding utf8
& $dotnet build "$work\Check.csproj" -c Release "-p:RestoreConfigFile=$desktop\NuGet.Config" -p:UseSharedCompilation=false --nologo
if ($LASTEXITCODE) { throw 'Failed to compile completion test.' }
foreach ($scenario in 'AfterAck','LostDone','FirstAck','WrongTransaction','Partial','Duplicate','Foreign','Abort') {
    & $dotnet "$work\bin\Release\net10.0-windows\Check.dll" "$work\$scenario" $scenario
    if ($LASTEXITCODE) { throw "Completion test failed: $scenario" }
    if ($Baseline) { break }
}
