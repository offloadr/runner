# A synthetic full package exercises the same verifier used after signing in release builds.
$ErrorActionPreference = 'Stop'
$originalEnvironment = @{}
foreach ($name in 'GITHUB_ACTIONS', 'GITHUB_SHA', 'GITHUB_REF', 'GITHUB_REPOSITORY') {
    $originalEnvironment[$name] = [Environment]::GetEnvironmentVariable($name)
}
$root = [IO.Directory]::CreateTempSubdirectory().FullName
try {
    $lib = Join-Path $root 'input/lib/app'
    $parameters = @{ Destination = $lib; Version = '1.2.3' }
    # Run the actual script in a disposable checkout, including the dirty source case.
    $checkout = Join-Path $root 'checkout'
    git clone --quiet --local (Split-Path $PSScriptRoot -Parent) $checkout
    if ($LASTEXITCODE) { throw 'Could not create fixture checkout.' }
    $script = Join-Path $checkout 'build/windows-materials.ps1'
    $revision = git -C $checkout rev-parse --verify HEAD
    if ($LASTEXITCODE) { throw 'Could not read fixture revision.' }
    $env:GITHUB_ACTIONS = 'false'
    & $script @parameters
    $local = Get-Content (Join-Path $lib 'SOURCE.txt') -Raw
    if ($local -like '*https://*' -or $local -notlike "*$revision*") { throw 'Local build advertises a public commit.' }
    $env:GITHUB_ACTIONS = 'true'
    $env:GITHUB_REPOSITORY = 'offloadr/runner'
    $env:GITHUB_REF = 'refs/heads/main'
    $env:GITHUB_SHA = $revision
    & $script @parameters
    & $script @parameters -CheckStaged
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
    if ((Get-Content (Join-Path $unpacked 'SOURCE.txt') -Raw).Trim() -cnotlike "*/tree/$revision") {
        throw 'Source link does not identify the checkout.'
    }

    # Repacking an artifact from a different revision must fail even when the version matches.
    $sourcePath = Join-Path $lib 'SOURCE.txt'
    $original = [IO.File]::ReadAllBytes($sourcePath)
    [IO.File]::WriteAllText($sourcePath, "Source and build instructions for Offloadr Runner 1.2.3`nhttps://github.com/offloadr/runner/tree/$('a' * 40)`n")
    try {
        & $script @parameters -CheckStaged
        throw 'Pre-sign check accepted stale source.'
    }
    catch {
        if ($_.Exception.Message -notlike '*SOURCE.txt*') { throw }
    }
    $stale = Join-Path $root 'stale.nupkg'
    [IO.Compression.ZipFile]::CreateFromDirectory((Join-Path $root 'input'), $stale)
    try {
        & $script @parameters -FullPackage $stale
        throw 'Verifier accepted a different source revision.'
    }
    catch {
        if ($_.Exception.Message -notlike '*SOURCE.txt*') { throw }
    }
    [IO.File]::WriteAllBytes($sourcePath, $original)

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
    Add-Content (Join-Path $checkout 'src/Offloadr.Runner.Agent/Program.cs') '// local edit'
    try {
        & $script @parameters -CheckStaged
        throw 'Verifier accepted a dirty checkout.'
    }
    catch {
        if ($_.Exception.Message -notlike 'Packaging requires a clean*') { throw }
    }
    Write-Output 'Package, companion, source, dirty checkout, missing and changed file checks passed.'
}
finally {
    foreach ($name in $originalEnvironment.Keys) {
        [Environment]::SetEnvironmentVariable($name, $originalEnvironment[$name])
    }
    Remove-Item -LiteralPath $root -Recurse -Force
}
