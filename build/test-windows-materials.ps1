# A synthetic full package exercises the same verifier used after signing in release builds.
$ErrorActionPreference = 'Stop'
$root = [IO.Directory]::CreateTempSubdirectory().FullName
try {
    $lib = Join-Path $root 'input/lib/app'
    $parameters = @{ Destination = $lib; Version = '1.2.3' }
    $script = Join-Path $PSScriptRoot 'windows-materials.ps1'
    & $script @parameters
    $package = Join-Path $root 'app.nupkg'
    $sidecar = Join-Path $root 'notices.zip'
    [IO.Compression.ZipFile]::CreateFromDirectory((Join-Path $root 'input'), $package)
    $installer = Join-Path $root 'Setup.exe'
    [IO.File]::WriteAllBytes($installer, [byte[]](1, 2, 3))
    try {
        & $script @parameters -FullPackage $package -Installer $installer
        throw 'Verifier accepted a stale installer.'
    }
    catch {
        if ($_.Exception.Message -notlike 'Setup does not contain*') { throw }
    }
    $stream = [IO.File]::OpenWrite($installer)
    try {
        $stream.Position = $stream.Length
        $stream.Write([IO.File]::ReadAllBytes($package))
        $stream.WriteByte(4)
    }
    finally { $stream.Dispose() }
    & $script @parameters -FullPackage $package -Installer $installer -Companion $sidecar
    $unpacked = Join-Path $root 'notices'
    [IO.Compression.ZipFile]::ExtractToDirectory($sidecar, $unpacked)
    foreach ($path in 'LICENSE.txt', 'SOURCE.txt', 'notices/windows/WebView2-LICENSE.txt',
        'notices/windows/Component-terms.txt', 'notices/common/protobuf-LICENSE.txt') {
        if ((Get-FileHash (Join-Path $lib $path)).Hash -ne (Get-FileHash (Join-Path $unpacked $path)).Hash) {
            throw "Companion archive differs at $path"
        }
    }
    if ((Get-Content (Join-Path $unpacked 'SOURCE.txt') -Raw) -notmatch '/tree/v1\.2\.3\s*$') { throw 'Wrong source link.' }

    foreach ($damage in 'modified', 'missing') {
        $path = Join-Path $lib 'notices/windows/WebView2-LICENSE.txt'
        if ($damage -eq 'modified') { Set-Content -LiteralPath $path -Value 'wrong' } else { Remove-Item -LiteralPath $path }
        $broken = Join-Path $root "$damage.nupkg"
        [IO.Compression.ZipFile]::CreateFromDirectory((Join-Path $root 'input'), $broken)
        try {
            & $script @parameters -FullPackage $broken
            throw "Verifier accepted $damage material."
        }
        catch {
            if ($_.Exception.Message -notlike '*WebView2-LICENSE.txt*') { throw }
        }
    }
    Write-Output 'Package, companion, source, missing file and changed file checks passed.'
}
finally {
    Remove-Item -LiteralPath $root -Recurse -Force
}
