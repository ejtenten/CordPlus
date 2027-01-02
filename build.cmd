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
"%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -Command ^
    "$ErrorActionPreference = 'Stop';" ^
    "if (-not (Get-ExecutionPolicy -List | Where-Object ExecutionPolicy -ne 'Undefined')) {" ^
    "    Set-ExecutionPolicy -Scope Process -ExecutionPolicy RemoteSigned -Force;" ^
    "}" ^
    "if ((Get-ExecutionPolicy) -eq 'RemoteSigned') {" ^
    "    $scripts = 'build.ps1', 'tools\build\Configuration.ps1', 'tools\build\Compile.ps1', 'tools\build\Publish.ps1', 'tools\icon.ps1', 'tools\sign.ps1';" ^
    "    $blocked = @($scripts | Where-Object { (Get-Content -LiteralPath $_ -Stream Zone.Identifier -ErrorAction SilentlyContinue) -contains 'ZoneId=3' });" ^
    "    if ($blocked.Count) {" ^
    "        Write-Host 'Windows marked these CordPlus build scripts as downloaded:'; $blocked | Out-Host;" ^
    "        if ((Read-Host 'Do you trust this source and want to unblock these files and build? [y/N]') -ne 'y') { exit 1 };" ^
    "        Unblock-File -LiteralPath $blocked;" ^
    "    }" ^
    "}" ^
    "& .\build.ps1"
set "result=%errorlevel%"
popd
exit /b %result%
