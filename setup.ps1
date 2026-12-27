[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$sdk = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'sdk-source.json') -Raw | ConvertFrom-Json
if ($sdk.rid -ne 'win-x64' -or $sdk.url -notmatch '^https://builds\.dotnet\.microsoft\.com/dotnet/Sdk/([0-9.]+)/dotnet-sdk-\1-win-x64\.zip$') {
    throw 'Expected an official Windows x64 SDK URL in sdk-source.json.'
}
$sdkVersion = $Matches[1]

function Restore-HarmonyWinDependency {
    param([string]$Name, [string]$Url, [string]$Sha512, [string[]]$RequiredFiles)
    $target = Join-Path $PSScriptRoot ".$Name"
    if (Test-Path -LiteralPath $target) {
        foreach ($file in $RequiredFiles) {
            if (-not (Test-Path -LiteralPath (Join-Path $target $file) -PathType Leaf)) {
                throw "Existing directory $target is missing $file. Move it aside before retrying."
            }
        }
        Write-Host "Using existing $target"
        return
    }

    if ($Sha512 -notmatch '^[0-9a-fA-F]{128}$') { throw "Invalid SHA512 for $Name." }
    $archive = Join-Path $PSScriptRoot "$Name.zip"
    if (-not (Test-Path -LiteralPath $archive)) {
        Write-Host "Downloading $Url"
        Add-Type -AssemblyName System.Net.Http
        $client = [System.Net.Http.HttpClient]::new()
        $client.Timeout = [TimeSpan]::FromMinutes(30)
        # A failed download cannot replace an existing archive or block a retry.
        $part = Join-Path $PSScriptRoot "$Name-$([Guid]::NewGuid()).zip"
        try {
            $source = $client.GetStreamAsync($Url).GetAwaiter().GetResult()
            try {
                $output = [IO.File]::Open($part, [IO.FileMode]::CreateNew, [IO.FileAccess]::Write)
                try { $source.CopyTo($output) } finally { $output.Dispose() }
            } finally { $source.Dispose() }
        } finally { $client.Dispose() }
        if ((Get-FileHash -LiteralPath $part -Algorithm SHA512).Hash -ne $Sha512) {
            throw "SHA512 mismatch for $part. Nothing was extracted."
        }
        [IO.File]::Move($part, $archive)
    } elseif ((Get-FileHash -LiteralPath $archive -Algorithm SHA512).Hash -ne $Sha512) {
        throw "SHA512 mismatch for $archive. Move it aside before retrying."
    }

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $stage = Join-Path $PSScriptRoot ".$Name-$([Guid]::NewGuid())"
    [IO.Compression.ZipFile]::ExtractToDirectory($archive, $stage)
    foreach ($file in $RequiredFiles) {
        if (-not (Test-Path -LiteralPath (Join-Path $stage $file) -PathType Leaf)) {
            throw "Missing $file in $stage."
        }
    }
    [IO.Directory]::Move($stage, $target)
    Write-Host "Restored $target"
}

Restore-HarmonyWinDependency -Name sdk -Url $sdk.url -Sha512 $sdk.hash -RequiredFiles @(
    'dotnet.exe', "sdk\$sdkVersion\dotnet.dll", "sdk\$sdkVersion\MSBuild.dll"
)
Restore-HarmonyWinDependency -Name bc -RequiredFiles @('lib\net6.0\BouncyCastle.Cryptography.dll', 'LICENSE.md') `
    -Url 'https://api.nuget.org/v3-flatcontainer/bouncycastle.cryptography/2.7.0/bouncycastle.cryptography.2.7.0.nupkg' `
    -Sha512 '2F2B3E749B61A43F2AB8E35A024455F647BC0E0113D02C015BDD4D7898CC547646BD144D3BC0E475179815F08138272F329CC9782DC3B8BAE946E9ED627ABD23'
