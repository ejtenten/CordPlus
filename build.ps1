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
        else { Write-Warning "Missing Phoenix 2.0.$id original in .work." }
    })
    if (!$inputs.Count) {
        throw 'No supported Phoenix originals found. Run python tools/profiles.py --list and supply a matching file in .work.'
    }
    $partial = $inputs.Count -lt @($profiles).Count
    if ($partial) {
        if ($Test) { throw 'The full regression suite requires all active Phoenix originals.' }
        $profiles = @($profiles | Where-Object { $paths[$_.build] })
        $selection = '--only=' + ($profiles.build -join ',')
        & $tools.Python tools\profiles.py $selection
        if ($LASTEXITCODE) { throw 'Invalid local Phoenix selection.' }
        $inputs = @($selection) + $inputs
        Write-Warning "Local build for Phoenix $($profiles.build -join ', ') only."
    }
    $release = New-ReleaseInfo -Root $PSScriptRoot
    if ($partial) { $release.Staged = Join-Path $PSScriptRoot 'build\CordPlus-local.exe' }
    $options = Get-CompilationOptions -Compiler $tools.Compiler
    Invoke-NativeBuild -Tools $tools -References $inputs
    & .\tools\icon.ps1
    $iconHash = (Get-FileHash -LiteralPath 'build\CordPlus.ico').Hash
    Invoke-ManagedBuild -Compiler $tools.Compiler -Options $options -Staged $release.Staged
    if ($partial) {
        Write-Host "Unsigned local installer: $($release.Staged)"
        return
    }
    & .\tools\sign.ps1 -Installer $release.Staged
    Confirm-Release -Staged $release.Staged

    if ($Test) {
        Invoke-BuildTests -Tools $tools -Options $options -Staged $release.Staged -Profiles $profiles -Paths $paths
    }
    Publish-Release -Release $release -Profiles $profiles -IconHash $iconHash
}
finally {
    $env:PYTHONDONTWRITEBYTECODE = $previousBytecode
    Pop-Location
}
