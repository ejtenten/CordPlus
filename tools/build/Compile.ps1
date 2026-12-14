function Invoke-PluginCompiler([hashtable]$Tools, [switch]$Fixture) {
    $flags = @('/nologo', '/c', '/utf-8', '/std:c++17', '/W4', '/WX', '/O2', '/Oi', '/GR-', '/Zl')
    if ($Fixture) {
        $flags += @('/Ibuild\fixture', '/Itests\fixture', '/Ibuild', '/Fobuild\fixture\plugins.obj')
    } else {
        & $Tools.Shader /nologo /T ps_4_1 /E Wallpaper /O3 /Qstrip_reflect /Qstrip_debug /Vn WallpaperPS /Fh build\wallpaper.h src\native\background\wallpaper.hlsl
        if ($LASTEXITCODE) { throw 'Background shader compilation failed.' }
        $flags += $Tools.Includes
        $flags += @('/Ibuild', '/Iplugins', '/Fobuild\plugins.obj')
    }
    & $Tools.Cpp @flags src\native\plugins.cpp
    if ($LASTEXITCODE) {
        if ($Fixture) { throw 'Native plugin fixture failed.' }
        throw 'Plugin build failed.'
    }
}

function Invoke-NativeBuild([hashtable]$Tools, [string]$Phoenix) {
    & $Tools.Python tools\catalog.py
    if ($LASTEXITCODE) { throw 'Invalid plugin catalog.' }
    Invoke-PluginCompiler -Tools $Tools
    & $Tools.Assembler /nologo /c /Isrc\native /Fobuild\settings.obj src\native\settings.asm
    if ($LASTEXITCODE) { throw 'Assembly failed.' }
    & $Tools.Python tools\build_settings.py $Phoenix
    if ($LASTEXITCODE) { throw 'Unsupported Phoenix binary or build error.' }
}

function Get-InstalledImageHash {
    if ((Get-Content -Raw build\Settings.g.cs) -cnotmatch 'const string CordPlus = "([a-f0-9]{64})"') {
        throw 'Missing installed image hash.'
    }
    return $Matches[1]
}

function Invoke-ManagedBuild([string]$Compiler, [hashtable]$Options, [string]$Staged) {
    $uninstaller = $Options.Uninstaller
    & $Compiler /target:winexe /out:build\Uninstall.exe @uninstaller
    if ($LASTEXITCODE) { throw 'Uninstaller compilation failed.' }

    $installer = $Options.Installer
    & $Compiler /target:winexe "/out:$Staged" @installer
    if ($LASTEXITCODE) { throw 'Installer compilation failed.' }
}

function Confirm-Release([string]$Staged) {
    $verification = Start-Process -FilePath $Staged -ArgumentList '--verify-release' -WindowStyle Hidden -Wait -PassThru
    if ($verification.ExitCode) { throw 'The installer could not verify its own signature or version.' }
}
