@echo off
setlocal
rem Let Windows PowerShell resolve its own modules when started from PowerShell 7.
set "PSModulePath="
if not "%~1"=="" (
    echo Use build.ps1 directly for custom build options. 1>&2
    exit /b 1
)
pushd "%~dp0" || exit /b 1
rem Windows can mark every script extracted from a GitHub ZIP as downloaded.
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -NonInteractive -Command ^
    "$ErrorActionPreference = 'Stop';" ^
    "Write-Host '' ; Write-Host '  CordPlus  ' -ForegroundColor Cyan -NoNewline; Write-Host ' /  Windows x64' -ForegroundColor Gray;" ^
    "Write-Host '  --------------------------------------------' -ForegroundColor DarkGray;" ^
    "try {" ^
    "New-Item -ItemType Directory -Force build | Out-Null;" ^
    "if (-not (Get-ExecutionPolicy -List | Where-Object ExecutionPolicy -ne 'Undefined')) {" ^
    "    Set-ExecutionPolicy -Scope Process -ExecutionPolicy RemoteSigned -Force;" ^
    "}" ^
    "if ((Get-ExecutionPolicy) -eq 'RemoteSigned') {" ^
    "    $scripts = 'build.ps1', 'tools\build\Configuration.ps1', 'tools\build\Compile.ps1', 'tools\build\Publish.ps1', 'tools\icon.ps1', 'tools\sign.ps1';" ^
    "    $blocked = @($scripts | Where-Object { (Get-Content -LiteralPath $_ -Stream Zone.Identifier -ErrorAction SilentlyContinue) -contains 'ZoneId=3' });" ^
    "    if ($blocked.Count) { Unblock-File -LiteralPath $blocked }" ^
    "}" ^
    "& .\build.ps1 -Compact *> .\build\build.log;" ^
    "} catch {" ^
    "    Write-Host '  BUILD FAILED' -ForegroundColor Red; Write-Host ('  ' + $_.Exception.Message);" ^
    "    if (Test-Path -LiteralPath .\build\build.log) {" ^
    "        $_ | Out-String | Out-File .\build\build.log -Append; Write-Host '  Details in build\build.log' -ForegroundColor Yellow;" ^
    "    };" ^
    "    Start-Sleep -Seconds 8; exit 1" ^
    "}" ^
    "Start-Sleep -Seconds 3"
set "result=%errorlevel%"
popd
exit /b %result%
