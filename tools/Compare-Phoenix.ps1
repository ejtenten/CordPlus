param([Parameter(Mandatory)][string]$Phoenix)
$ErrorActionPreference = 'Stop'
$file = (Resolve-Path -LiteralPath $Phoenix).Path
if (Test-Path -LiteralPath "$file.cordplus-original") { $file = "$file.cordplus-original" }
Push-Location (Join-Path $PSScriptRoot '..')
try {
    New-Item -ItemType Directory -Force build | Out-Null
    $compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    . "$PSScriptRoot\build\Configuration.ps1"
    $layout = Get-PhoenixLayoutOptions
    & $compiler /nologo /target:exe /platform:x64 /optimize+ /out:build\PhoenixReport.exe @layout tools\PhoenixReport.cs
    if ($LASTEXITCODE) { throw 'Could not compile PhoenixReport.' }
    & .\build\PhoenixReport.exe $file
    $result = $LASTEXITCODE
} finally {
    Pop-Location
}
exit $result
