param(
    [string]$Phoenix = "$env:LOCALAPPDATA\Discord\phoenix-2.0.101321\Discord.exe",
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
    if (Test-Path -LiteralPath "$Phoenix.cordplus-original") {
        $Phoenix = "$Phoenix.cordplus-original"
    }
    $release = New-ReleaseInfo -Root $PSScriptRoot
    $options = Get-CompilationOptions -Compiler $tools.Compiler

    Invoke-NativeBuild -Tools $tools -Phoenix $Phoenix
    $imageHash = Get-InstalledImageHash
    & .\tools\icon.ps1
    $iconHash = (Get-FileHash -LiteralPath 'build\CordPlus.ico').Hash
    Invoke-ManagedBuild -Compiler $tools.Compiler -Options $options -Staged $release.Staged
    & .\tools\sign.ps1 -Installer $release.Staged
    Confirm-Release -Staged $release.Staged

    if ($Test) {
        Invoke-BuildTests -Tools $tools -Options $options -Staged $release.Staged -Phoenix $Phoenix
    }
    Publish-Release -Release $release -ImageHash $imageHash -IconHash $iconHash
}
finally {
    $env:PYTHONDONTWRITEBYTECODE = $previousBytecode
    Pop-Location
}
