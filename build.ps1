param(
    [string]$Phoenix,
    [string]$Phoenix101652,
    [string]$Phoenix101989,
    [string]$Phoenix102170,
    [switch]$Test
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\tools\build\Configuration.ps1"
. "$PSScriptRoot\tools\build\Compile.ps1"
. "$PSScriptRoot\tools\build\Tests.ps1"
. "$PSScriptRoot\tools\build\Publish.ps1"

$previousBytecode = $env:PYTHONDONTWRITEBYTECODE
Push-Location $PSScriptRoot
try {
    $env:PYTHONDONTWRITEBYTECODE = '1'
    $tools = Get-BuildTools
    New-Item -ItemType Directory -Force build | Out-Null
    if (!$Phoenix) {
        $Phoenix = "$env:LOCALAPPDATA\Discord\phoenix-2.0.101321\Discord.exe"
        $cache = Join-Path $PSScriptRoot '.work\phoenix-2.0.101321.original'
        if (Test-Path -LiteralPath $cache) { $Phoenix = $cache }
    }
    if (Test-Path -LiteralPath "$Phoenix.cordplus-original") {
        $Phoenix = "$Phoenix.cordplus-original"
    }
    $release = New-ReleaseInfo -Root $PSScriptRoot
    $options = Get-CompilationOptions -Compiler $tools.Compiler

    $Phoenix101652 = Get-CurrentReference $Phoenix101652
    $Phoenix101989 = Get-CurrentReference $Phoenix101989 101989
    $Phoenix102170 = Get-CurrentReference $Phoenix102170 102170
    Invoke-NativeBuild -Tools $tools -Phoenix $Phoenix -Phoenix101652 $Phoenix101652 -Phoenix101989 $Phoenix101989 -Phoenix102170 $Phoenix102170
    $imageHash = Get-InstalledImageHash
    & .\tools\icon.ps1
    $iconHash = (Get-FileHash -LiteralPath 'build\CordPlus.ico').Hash
    Invoke-ManagedBuild -Compiler $tools.Compiler -Options $options -Staged $release.Staged
    & .\tools\sign.ps1 -Installer $release.Staged
    Confirm-Release -Staged $release.Staged

    if ($Test) {
        & $tools.Python tools\phoenix_map.py $Phoenix
        if ($LASTEXITCODE) { throw 'Phoenix layout verification failed.' }
        & $tools.Python tools\phoenix_map.py --current $Phoenix101652
        if ($LASTEXITCODE) { throw 'Phoenix 101652 layout verification failed.' }
        & $tools.Python tools\phoenix_map.py --latest $Phoenix101989
        if ($LASTEXITCODE) { throw 'Phoenix 101989 layout verification failed.' }
        Invoke-BuildTests -Tools $tools -Options $options -Staged $release.Staged -Phoenix $Phoenix -Phoenix101652 $Phoenix101652 -Phoenix101989 $Phoenix101989 -Phoenix102170 $Phoenix102170
    }
    Publish-Release -Release $release -ImageHash $imageHash -IconHash $iconHash
}
finally {
    $env:PYTHONDONTWRITEBYTECODE = $previousBytecode
    Pop-Location
}
