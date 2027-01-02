param(
    [string]$Phoenix,
    [string]$Phoenix101652,
    [string]$Phoenix101989,
    [string]$Phoenix102170,
    [switch]$Test,
    [hashtable]$References = @{}
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\tools\build\Configuration.ps1"
. "$PSScriptRoot\tools\build\Compile.ps1"
. "$PSScriptRoot\tools\build\Publish.ps1"
if ($Test) {
    $suite = Join-Path $PSScriptRoot 'tools\build\Tests.ps1'
    if (!(Test-Path -LiteralPath $suite -PathType Leaf)) {
        throw 'The optional -Test switch requires the local regression suite.'
    }
    . $suite
}

$previousBytecode = $env:PYTHONDONTWRITEBYTECODE
Push-Location $PSScriptRoot
try {
    $env:PYTHONDONTWRITEBYTECODE = '1'
    $tools = Get-BuildTools
    New-Item -ItemType Directory -Force build | Out-Null
    & $tools.Python tools\profiles.py
    if ($LASTEXITCODE) { throw 'Invalid Phoenix profile catalog or release history.' }
    $profiles = Get-Content -Raw build\profiles.json | ConvertFrom-Json
    Save-PhoenixReferences $profiles
    # Keep the existing named overrides. Future builds use -References @{'123456' = '...'}.
    $paths = @{
        '101321' = $Phoenix
        '101652' = $Phoenix101652
        '101989' = $Phoenix101989
        '102170' = $Phoenix102170
    }
    foreach ($id in $References.Keys) {
        if ([string]$id -notin $profiles.build) { throw "Inactive or unknown Phoenix profile: $id" }
        $paths[[string]$id] = $References[$id]
    }
    $inputs = @(foreach ($profile in $profiles) {
        $id = $profile.build
        $paths[$id] = Get-CurrentReference $paths[$id] $id
        if ($paths[$id]) { $paths[$id] }
    })
    if (!$inputs.Count) {
        throw 'No supported Phoenix originals found. Run python tools/profiles.py --list and supply a matching file in .work.'
    }
    $partial = $inputs.Count -lt @($profiles).Count
    $hasSigningKey = Test-Path -LiteralPath "$env:LOCALAPPDATA\CordPlusBuild\release-key.dpapi" -PathType Leaf
    $localBuild = $partial -or !$hasSigningKey
    if ($Test -and $localBuild) { throw 'Release tests require all active Phoenix originals and a signing key.' }
    if ($partial) {
        $profiles = @($profiles | Where-Object { $paths[$_.build] })
        $selection = '--only=' + ($profiles.build -join ',')
        & $tools.Python tools\profiles.py $selection
        if ($LASTEXITCODE) { throw 'Invalid local Phoenix selection.' }
        $inputs = @($selection) + $inputs
    }
    $release = New-ReleaseInfo -Root $PSScriptRoot
    if ($localBuild) {
        Write-Host "Building for Phoenix $($profiles.build -join ', ')"
    }
    Invoke-NativeBuild -Tools $tools -References $inputs
    & .\tools\icon.ps1
    $iconHash = (Get-FileHash -LiteralPath 'build\CordPlus.ico').Hash
    $localSigner = $null
    try {
        $packageKey = 'src\ReleaseKey.txt'
        if (!$hasSigningKey) {
            # InstallChecker verifies the installer before copying it. Bind a
            # local package to its own one-use key without changing the release key.
            $localSigner = [Security.Cryptography.RSACng]::new(3072)
            $packageKey = 'build\LocalPublicKey.txt'
            $publicBlob = $localSigner.Key.Export([Security.Cryptography.CngKeyBlobFormat]::GenericPublicBlob)
            Set-Content -LiteralPath $packageKey -Encoding Ascii -Value ([Convert]::ToBase64String($publicBlob))
        }
        $options = Get-CompilationOptions -Compiler $tools.Compiler -PackageKey $packageKey
        Invoke-ManagedBuild -Compiler $tools.Compiler -Options $options -Staged $release.Staged
        & .\tools\sign.ps1 -Installer $release.Staged -LocalSigner $localSigner -LocalBuild:$localBuild
    } finally {
        if ($localSigner) { $localSigner.Dispose() }
    }
    Confirm-Release -Staged $release.Staged
    if ($localBuild) {
        Publish-Installer -Release $release -IconHash $iconHash
        if ($hasSigningKey) { Write-Host "Signed and verified installer: $($release.Installer)" }
        else { Write-Host "Installer verified with a temporary build key: $($release.Installer)" }
        return
    }

    if ($Test) {
        Invoke-BuildTests -Tools $tools -Options $options -Staged $release.Staged -Profiles $profiles -Paths $paths
    }
    Publish-Release -Release $release -Profiles $profiles -IconHash $iconHash
}
finally {
    $env:PYTHONDONTWRITEBYTECODE = $previousBytecode
    Pop-Location
}
