param([string]$Mode='--test')
$ErrorActionPreference='Stop'
Set-Location (Split-Path $PSScriptRoot)
$bc=(Resolve-Path .bc/lib/net6.0/BouncyCastle.Cryptography.dll).Path
Add-Type -Path $bc
$files=(Get-ChildItem validation/Global.cs,validation/Loopback.cs,Desktop/InboxLocation.cs,Desktop/TransferService.cs,upstream/src/LumiShare.Core/DeviceIdentity.cs,upstream/src/LumiShare.Core/Network/*.cs,upstream/src/LumiShare.Core/Transfer/*.cs,upstream/src/LumiShare.Core/Protocol/*.cs).FullName
Add-Type -Path $files -ReferencedAssemblies (@((Get-ChildItem "$PSHOME/ref/*.dll").FullName)+$bc) -CompilerOptions '/nullable:enable','/nowarn:1701,1702,0618' -IgnoreWarnings -WarningAction SilentlyContinue
[void][HarmonyWin.Desktop.Loopback]::Run($PWD.Path).GetAwaiter().GetResult()
