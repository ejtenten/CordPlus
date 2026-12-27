param(
    [ValidateSet('All', 'History', 'Discovery', 'Rebuilds', 'Edges', 'Plugins', 'Release')]
    [string]$Suite = 'All'
)
$ErrorActionPreference = 'Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    . "$PSScriptRoot\build\Configuration.ps1"
    . "$PSScriptRoot\build\Compile.ps1"
    New-Item -ItemType Directory -Force build | Out-Null
    $compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    $layout = Get-PhoenixLayoutOptions
    $stock = Get-CurrentReference '' 102170

    # Separate from All so tests can run before a signed package exists.
    if ($Suite -eq 'Release') {
        $options = (Get-CompilationOptions $compiler).FileTests
        & $compiler /target:exe /out:build\ReleaseLayout.exe @options tests\ReleaseLayout.cs
        if ($LASTEXITCODE) { throw 'Release verification requires current generated files.' }
        & python tests\phoenix_updates.py build\ReleaseLayout.exe $stock --release
        if ($LASTEXITCODE) { throw 'Signed CordPlus regression scenarios failed.' }
    }

    if ($Suite -in 'All', 'Plugins') {
        $options = (Get-CompilationOptions $compiler).FileTests
        & $compiler /target:exe /out:build\PluginIsolation.exe @options tests\PluginIsolation.cs
        if ($LASTEXITCODE) { throw 'Plugin isolation requires current generated files.' }
        & .\build\PluginIsolation.exe (Get-CurrentReference '' 101989) $stock
        if ($LASTEXITCODE) { throw 'Plugin isolation failed.' }
    }

    if ($Suite -in 'All', 'History', 'Discovery') {
        $current = Get-CurrentReference '' 101652
        $latest = Get-CurrentReference '' 101989
    }
    if ($Suite -in 'All', 'History') {
        & $compiler /nologo /target:exe /platform:x64 /optimize+ /out:build\PhoenixFamilies.exe @layout tests\PhoenixFamilies.cs
        if ($LASTEXITCODE) { throw 'Could not compile the history test.' }
        & .\build\PhoenixFamilies.exe $current $latest $stock
        if ($LASTEXITCODE) { throw 'Unexpected historical Phoenix result.' }
    }
    if ($Suite -in 'All', 'Discovery') {
        # Reuse the generated native payloads. No signing or publication.
        $first = Get-CurrentReference '' 101321
        $options = (Get-CompilationOptions $compiler).FileTests
        & $compiler /target:exe /out:build\Discovery.exe @options tests\ProfileMigration.cs
        if ($LASTEXITCODE) { throw 'Discovery requires generated build files. See README.md.' }
        & .\build\Discovery.exe $first $current $latest $stock --discover
        if ($LASTEXITCODE) { throw 'Signed Phoenix discovery failed.' }
    }
    if ($Suite -in 'All', 'Rebuilds', 'Edges') {
        & $compiler /nologo /target:exe /platform:x64 /optimize+ /out:build\PhoenixReport.exe @layout tools\PhoenixReport.cs
        if ($LASTEXITCODE) { throw 'Could not compile PhoenixReport.' }
        if ($Suite -ne 'Edges') {
            & python tests\phoenix_updates.py build\PhoenixReport.exe $stock --rebuilds
            if ($LASTEXITCODE) { throw 'Phoenix relocation scenarios failed.' }
        }
        if ($Suite -ne 'Rebuilds') {
            & python tests\phoenix_updates.py build\PhoenixReport.exe $stock
            if ($LASTEXITCODE) { throw 'Phoenix regression scenarios failed.' }
        }
    }
}
finally {
    Pop-Location
}
