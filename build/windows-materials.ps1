# The same inventory supplies the install folder, the companion archive and the check of the signed package.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Destination,
    [Parameter(Mandatory)][string]$Version,
    [switch]$CheckStaged,
    [string]$FullPackage,
    [string]$Installer,
    [string]$Companion
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$files = [ordered]@{
    'LICENSE.txt' = Join-Path $root 'LICENSE'
    'THIRD-PARTY-NOTICES.md' = Join-Path $root 'THIRD-PARTY-NOTICES.md'
}
foreach ($group in 'common', 'windows') {
    $directory = Join-Path $root "notices/$group"
    foreach ($f in Get-ChildItem -LiteralPath $directory -File -Recurse) {
        $path = [IO.Path]::GetRelativePath($root, $f.FullName).Replace('\', '/')
        $files[$path] = $f.FullName
    }
}
foreach ($required in 'common/protobuf-LICENSE.txt', 'common/grpc-dotnet-LICENSE.txt',
    'windows/WebView2-LICENSE.txt', 'windows/WebView2-NOTICE.txt', 'windows/Component-terms.txt') {
    if (-not $files.Contains("notices/$required")) { throw "Missing $required." }
}
# Only an official build from main has a public commit we can link to.
# A local package still identifies the exact checkout for its distributor.
$revision = git -C $root rev-parse --verify HEAD
if ($LASTEXITCODE -or $revision -cnotmatch '^[0-9a-f]{40}$') { throw 'Cannot identify the runner source commit.' }
$changes = git -C $root status --porcelain --untracked-files=normal
if ($LASTEXITCODE) { throw 'Cannot verify the runner checkout.' }
$official = $env:GITHUB_ACTIONS -eq 'true' -and $env:GITHUB_REPOSITORY -eq 'offloadr/runner' -and $env:GITHUB_REF -eq 'refs/heads/main'
if ($changes -and ($official -or $CheckStaged -or $FullPackage)) { throw 'Packaging requires a clean runner checkout.' }
if ($official) {
    if ($revision -cne $env:GITHUB_SHA) { throw 'The runner checkout differs from the release commit.' }
    $source = "Source and build instructions for Offloadr Runner $Version`nhttps://github.com/offloadr/runner/tree/$revision`n"
}
else {
    $source = "Local build of Offloadr Runner $Version. Obtain the source and build instructions from the builder.`n"
    if (-not $changes) { $source += "Checkout revision: $revision`n" }
}
$files['SOURCE.txt'] = $null
Add-Type -AssemblyName System.IO.Compression.FileSystem
# Velopack embeds the full package verbatim. Check after signing, since Setup
# and the update feed are separate downloads and either could be stale.
if ($Installer) {
    if (-not $FullPackage) { throw 'Installer verification requires the full package.' }
    if (-not ('RunnerSetupVerifier' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.IO;
public static class RunnerSetupVerifier
{
    public static bool ContainsPackage(string setup, string package)
    {
        byte[] content = File.ReadAllBytes(package);
        return content.Length != 0 && File.ReadAllBytes(setup).AsSpan().IndexOf(content.AsSpan()) >= 0;
    }
}
'@
    }
    if (-not [RunnerSetupVerifier]::ContainsPackage($Installer, $FullPackage)) {
        throw 'Setup does not contain the verified full update package.'
    }
}
$package = $null
$sidecar = $null
try {
    if ($FullPackage) { $package = [IO.Compression.ZipFile]::OpenRead($FullPackage) }
    if ($Companion) { $sidecar = [IO.Compression.ZipFile]::Open($Companion, 'Create') }
    foreach ($path in $files.Keys) {
        $file = Join-Path $Destination $path
        [byte[]]$expected = if ($files[$path]) { ,([IO.File]::ReadAllBytes($files[$path])) } else { ,([Text.Encoding]::UTF8.GetBytes($source)) }
        if ($expected.Length -eq 0) { throw "Empty distribution material $path." }
        if ($CheckStaged) {
            $actual = [Security.Cryptography.SHA256]::HashData([IO.File]::ReadAllBytes($file))
            if ([Convert]::ToHexString($actual) -ne [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($expected))) {
                throw "Incorrect staged distribution material: $path"
            }
        }
        elseif ($package) {
            $entries = @($package.Entries | Where-Object { $_.FullName -eq "lib/app/$path" })
            if ($entries.Count -ne 1) { throw "Expected one copy of $path in the update." }
            $stream = $entries[0].Open()
            try { $actual = [Security.Cryptography.SHA256]::HashData($stream) }
            finally { $stream.Dispose() }
            if ([Convert]::ToHexString([byte[]]$actual) -ne [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([byte[]]$expected))) {
                throw "Incorrect distribution material in the update: $path"
            }
        }
        else {
            [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($file))
            [IO.File]::WriteAllBytes($file, [byte[]]$expected)
        }
        if ($sidecar) {
            $out = $sidecar.CreateEntry($path).Open()
            try { $out.Write([byte[]]$expected, 0, $expected.Length) }
            finally { $out.Dispose() }
        }
    }
}
finally {
    if ($package) { $package.Dispose() }
    if ($sidecar) { $sidecar.Dispose() }
}
