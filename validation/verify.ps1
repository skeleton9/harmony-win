[CmdletBinding()]
param(
    [string] $ReceivedPath,
    [datetime] $Since = [datetime]::MinValue
)
$ErrorActionPreference = 'Stop'
if (-not $PSBoundParameters.ContainsKey('ReceivedPath')) {
    if (-not ('InboxLocation' -as [type])) { Add-Type -Path "$PSScriptRoot\..\Desktop\InboxLocation.cs" }
    $ReceivedPath = [InboxLocation]::DefaultPath()
}
$manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'manifest.json') -Raw | ConvertFrom-Json
$inbox = Get-Item -LiteralPath $ReceivedPath
if (-not $inbox.PSIsContainer) { throw 'ReceivedPath must be a folder.' }
if ($inbox.FullName -eq (Get-Item -LiteralPath (Join-Path $PSScriptRoot 'files')).FullName) {
    throw 'Cannot use the fixture directory as a return path.'
}
$candidates = @(Get-ChildItem -LiteralPath $inbox.FullName -File -Recurse | Where-Object {
    $_.CreationTime -ge $Since -and $_.Extension -notin '.part', '.tmp'
})
$result = foreach ($item in $manifest) {
    $source = Join-Path $PSScriptRoot "files\$($item.Name)"
    $originalHash = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash
    if ($originalHash -ne $item.SHA256) { throw "Original fixture changed: $source" }
    $matching = @($candidates | Where-Object { $_.Length -eq $item.Bytes } | Sort-Object CreationTime -Descending)
    $status = 'MISSING'
    $candidatePath = $null
    $hash = $null
    foreach ($file in $matching) {
        $candidatePath = $file.FullName
        if ($candidatePath -eq (Get-Item -LiteralPath $source).FullName) { throw 'Source found in the return path.' }
        $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash
        if ($hash -eq $item.SHA256) {
            $status = 'PASS'
            break
        }
        $status = 'HASH_MISMATCH'
    }
    if ($status -eq 'MISSING' -and $candidates.Name -contains $item.Name) { $status = 'SIZE_MISMATCH' }
    [PSCustomObject]@{
        Name = $item.Name
        Status = $status
        ExpectedBytes = $item.Bytes
        ExpectedSHA256 = $item.SHA256
        ActualSHA256 = $hash
        ReturnFile = $candidatePath
    }
}
$result
if (@($result | Where-Object Status -ne 'PASS').Count -gt 0) { exit 1 }
