param([string]$Out='app')
$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$destination=Join-Path $PSScriptRoot 'release'
New-Item -ItemType Directory -Force $destination | Out-Null
$path=Join-Path $destination 'HarmonyWin-0.1.19-x64.zip'
$zip=[IO.Compression.ZipFile]::Open($path,[IO.Compression.ZipArchiveMode]::Create)
function Add-PackageEntry([string] $src,[string] $name) {
    $item=Get-Item -LiteralPath $src
    if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){throw $src}
    [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$item.FullName,$name.Replace('\','/'),[IO.Compression.CompressionLevel]::Fastest)
}
try {
    foreach($file in 'HarmonyWin.exe','HarmonyWin.dll','HarmonyWin.deps.json','HarmonyWin.runtimeconfig.json','BouncyCastle.Cryptography.dll','BouncyCastle-LICENSE.md','LumiShare-LICENSE.txt'){
        Add-PackageEntry "$Out\$file" "app/$file"
    }
    foreach($file in 'LICENSE.txt','ThirdPartyNotices.txt','dotnet.exe'){Add-PackageEntry ".sdk\$file" ".sdk/$file"}
    foreach($dir in 'host\fxr','shared\Microsoft.NETCore.App','shared\Microsoft.WindowsDesktop.App'){
        foreach($file in Get-ChildItem -LiteralPath ".sdk\$dir" -Recurse -File){
            Add-PackageEntry $file.FullName ([IO.Path]::GetRelativePath($PSScriptRoot,$file.FullName))
        }
    }
    Add-PackageEntry '使用说明.txt' '使用说明.txt'
}finally{$zip.Dispose()}
$entries=[IO.Compression.ZipFile]::OpenRead($path)
try{
    $entries.Entries | Where-Object FullName -Match '(^app/HarmonyWin.exe|hostfxr.dll|coreclr.dll|System.Windows.Forms.dll)$' | Format-Table FullName,Length
    if($entries.Entries.FullName -match '(^|/)(state|Received|harmony-win-received)/|\.pem$'){throw 'Unexpected user data'}
}finally{$entries.Dispose()}
Get-FileHash $path | Format-List
