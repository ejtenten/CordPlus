function Save-PhoenixReferences([array]$Profiles, [string]$Discord = "$env:LOCALAPPDATA\Discord") {
    $work = New-Item -ItemType Directory -Force .work
    if (!(Test-Path -LiteralPath $Discord -PathType Container)) { return }
    foreach ($dir in Get-ChildItem -LiteralPath $Discord -Directory -Filter 'phoenix-2.0.*') {
        if ($dir.Name -notmatch '^phoenix-2\.0\.([1-9][0-9]{4,8})$') { continue }
        $id = $Matches[1]
        $target = Join-Path $work.FullName "$($dir.Name).original"
        if (Test-Path -LiteralPath $target) { continue }
        $source = Join-Path $dir.FullName 'Discord.exe'
        if (Test-Path -LiteralPath "$source.cordplus-original" -PathType Leaf) {
            $source += '.cordplus-original'
        }
        if (!(Test-Path -LiteralPath $source -PathType Leaf)) { continue }
        $temp = Join-Path $work.FullName "$([guid]::NewGuid()).exe"
        try {
            [IO.File]::Copy($source, $temp)
            $profile = $Profiles | Where-Object { $_.build -eq $id }
            if ($profile) {
                if ((Get-FileHash -LiteralPath $temp -Algorithm SHA256).Hash -ne $profile.original) {
                    Write-Warning "Skipping Phoenix $id - unexpected original hash."
                    continue
                }
            } else {
                $signature = Get-AuthenticodeSignature -LiteralPath $temp
                if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'CN="?Discord Inc\.') {
                    Write-Warning "Skipping unverified Phoenix $id."
                    continue
                }
                Write-Warning "Phoenix $id has no active profile. Saving for future builds."
            }
            [IO.File]::Move($temp, $target)
            Write-Host "Saved $target"
        } finally {
            if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) }
        }
    }
}

function Get-PluginCompilerFlags {
    @('/nologo', '/c', '/utf-8', '/std:c++17', '/W4', '/WX', '/O2', '/Oi', '/GR-', '/Zl')
}

function Invoke-PluginCompiler([hashtable]$Tools, [switch]$Fixture) {
    $flags = Get-PluginCompilerFlags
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

function Get-CurrentReference([string]$Path, [string]$Build = "101652") {
    if (!$Path) {
        $Path = ".work\phoenix-2.0.$Build.original"
        if (!(Test-Path -LiteralPath $Path -PathType Leaf)) { return }
    }
    if (Test-Path -LiteralPath "$Path.cordplus-original") { $Path += '.cordplus-original' }
    return (Resolve-Path -LiteralPath $Path -ErrorAction Stop).Path
}

function Invoke-CommunityCompiler([hashtable]$Tools) {
    $includes = $Tools.Includes
    $libraries = $Tools.Libraries
    & $Tools.Cpp /nologo /std:c++17 /EHsc /MT /W4 /WX /O2 /guard:cf @includes /Fobuild\Host.obj /Febuild\CommunityHost.exe src\community\Host.cpp /link @libraries /guard:cf advapi32.lib userenv.lib
    if ($LASTEXITCODE) { throw 'Community host compilation failed.' }
}

function Invoke-NativeBuild([hashtable]$Tools, [string[]]$References) {
    Invoke-CommunityCompiler $Tools
    & $Tools.Python tools\catalog.py
    if ($LASTEXITCODE) { throw 'Invalid plugin catalog.' }
    Invoke-PluginCompiler -Tools $Tools
    & $Tools.Assembler /nologo /c /Isrc\native /Fobuild\settings.obj src\native\settings.asm
    if ($LASTEXITCODE) { throw 'Assembly failed.' }
    New-Item -ItemType Directory -Force build\101652 | Out-Null
    & $Tools.Python tools\build_settings.py --catalog-101652
    if ($LASTEXITCODE) { throw 'Invalid 101652 catalog.' }
    # These profiles share a plugin catalog and C++ source, but use different assembly adapters.
    New-Item -ItemType Directory -Force build\101989 | Out-Null
    foreach ($profileId in '101652', '101989') {
        $flags = Get-PluginCompilerFlags
        if ($profileId -eq '101989') { $flags += '/DCP_101989' }
        $flags += $Tools.Includes
        & $Tools.Cpp @flags /Ibuild\101652 /Ibuild /Iplugins "/Fobuild\$profileId\plugins.obj" src\native\phoenix_101652.cpp
        if ($LASTEXITCODE) { throw "Phoenix $profileId compilation failed." }
        & $Tools.Assembler /nologo /c /Isrc\native "/Fobuild\$profileId\settings.obj" "src\native\phoenix_$profileId.asm"
        if ($LASTEXITCODE) { throw "Phoenix $profileId assembly failed." }
    }
    & $Tools.Python tools\build_settings.py @References
    if ($LASTEXITCODE) { throw 'Unsupported Phoenix binary or build error.' }
}

function Get-InstalledImageHash([string]$Directory = 'build') {
    $path = Join-Path $Directory 'Settings.g.cs'
    if ((Get-Content -Raw -LiteralPath $path) -cnotmatch 'const string CordPlus = "([a-f0-9]{64})"') {
        throw "Missing installed image hash in $path."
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
