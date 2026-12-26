param([Parameter(Mandatory)][string]$Phoenix)
$ErrorActionPreference = 'Stop'
$file = (Resolve-Path -LiteralPath $Phoenix).Path
if (Test-Path -LiteralPath "$file.cordplus-original") { $file = "$file.cordplus-original" }
Push-Location (Join-Path $PSScriptRoot '..')
try {
    New-Item -ItemType Directory -Force build | Out-Null
    $compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    & $compiler /nologo /target:exe /platform:x64 /optimize+ /out:build\PhoenixReport.exe /resource:src\phoenix\phoenix.map,CordPlus.PhoenixMap /resource:src\phoenix\phoenix_101652.map,CordPlus.PhoenixMap101652 /resource:src\phoenix\phoenix_101989.map,CordPlus.PhoenixMap101989 src\phoenix\PhoenixLayout.cs src\phoenix\PhoenixPortable.cs tools\PhoenixReport.cs
    if ($LASTEXITCODE) { throw 'Could not compile PhoenixReport.' }
    & .\build\PhoenixReport.exe $file
    $result = $LASTEXITCODE
} finally {
    Pop-Location
}
exit $result
