function Get-BuildTools {
    $assembler = Get-ChildItem "${env:ProgramFiles(x86)}\Microsoft Visual Studio\*\*\VC\Tools\MSVC\*\bin\Hostx64\x64\ml64.exe" |
        Sort-Object FullName | Select-Object -Last 1
    if (!$assembler) { throw 'Install Visual Studio Build Tools with MSVC x64.' }
    $sdk = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Windows Kits\10'
    $fxc = Get-ChildItem "$sdk\bin\*\x64\fxc.exe" | Sort-Object FullName | Select-Object -Last 1
    if (!$fxc) { throw 'Install the Windows SDK with the Direct3D shader compiler.' }
    $include = Join-Path "$sdk\Include" $fxc.Directory.Parent.Name
    $compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    $interpreters = @(Get-Command python -CommandType Application)
    $python = ($interpreters | Where-Object { $_.Source -notlike '*\WindowsApps\*' } | Select-Object -First 1).Source
    if (!$python) { $python = $interpreters[0].Source }
    return @{
        Assembler = $assembler.FullName
        Shader = $fxc.FullName
        Includes = @("/I$($assembler.Directory.Parent.Parent.Parent.FullName)\include",
            "/I$include\um", "/I$include\shared", "/I$include\ucrt", "/I$include\winrt")
        Libraries = @("/LIBPATH:$($assembler.Directory.Parent.Parent.Parent.FullName)\lib\x64",
            "/LIBPATH:$sdk\Lib\$($fxc.Directory.Parent.Name)\um\x64",
            "/LIBPATH:$sdk\Lib\$($fxc.Directory.Parent.Name)\ucrt\x64")
        Cpp = Join-Path $assembler.DirectoryName 'cl.exe'
        Compiler = $compiler
        Python = $python
    }
}

function New-ReleaseInfo([string]$Root) {
    $version = [version]([xml](Get-Content -Raw src\app.manifest)).assembly.assemblyIdentity.version
    if ($version.Revision -lt 0) { throw 'Set all four version fields in app.manifest.' }
    $label = if ($version.Revision) { $version.ToString() } else { $version.ToString(3) }
    $fileName = 'CordPlus-' + $label.Replace('.', '_') + '.exe'
    # Keep three fields in the release filename and feed for 0.3.9 clients.
    $display = if ($version.Build -or $version.Revision -or $version -ge [version]'0.6.0.0') { $label } else { $version.ToString(2) }
    Set-Content -Encoding Ascii build\version.h @(
        "#define CP_VERSION ""$label"""
        "#define CP_DISPLAY ""$display"""
    )
    $currentHistory = @()
    $latestHistory = @()
    $stableHistory = @()
    $seen = @{}
    $history = @(foreach ($line in Get-Content -LiteralPath 'src\releases.txt') {
        if ($line -cnotmatch '^([a-f0-9]{64}) .+$') { throw 'Invalid installed image hash in src\releases.txt.' }
        $hash = $Matches[1]
        if ($seen.ContainsKey($hash)) { throw "Duplicate installed image hash in src\releases.txt: $hash" }
        $seen[$hash] = $true
        if ($line.EndsWith(' 2.0.101652')) { $currentHistory += $hash; continue }
        if ($line.EndsWith(' 2.0.101989')) { $latestHistory += $hash; continue }
        if ($line.EndsWith(' 2.0.102170')) { $stableHistory += $hash; continue }
        if ($line -match ' \d+\.\d+\.\d{5,}$') { throw "Unknown Phoenix profile in src\releases.txt: $line" }
        $hash
    })
    Set-Content -Encoding Ascii build\Version.g.cs @(
        "[assembly: System.Reflection.AssemblyVersion(""$version"")]"
        ''
        'internal static class ReleaseHistory'
        '{'
        '    internal static readonly string[] Hashes ='
        '    {'
        foreach ($hash in $history) { '        "' + $hash + '",' }
        '    };'
        '    internal static readonly string[] CurrentHashes ='
        '    {'
        foreach ($hash in $currentHistory) { '        "' + $hash + '",' }
        '    };'
        '    internal static readonly string[] LatestHashes ='
        '    {'
        foreach ($hash in $latestHistory) { '        "' + $hash + '",' }
        '    };'
        '    internal static readonly string[] StableHashes ='
        '    {'
        foreach ($hash in $stableHistory) { '        "' + $hash + '",' }
        '    };'
        '}'
    )
    return @{
        Root = $Root
        Label = $label
        History = $history
        CurrentHistory = $currentHistory
        LatestHistory = $latestHistory
        StableHistory = $stableHistory
        Staged = Join-Path $Root "build\$fileName"
        Installer = Join-Path $Root $fileName
    }
}

# The standalone report and all production binaries must scan with the same maps.
function Get-PhoenixLayoutOptions {
    @(
        'src\phoenix\PhoenixLayout.cs', 'src\phoenix\PhoenixSearch.cs', 'src\phoenix\PhoenixPortable.cs', 'src\phoenix\PhoenixPlugins.cs'
        '/resource:src\phoenix\phoenix.map,CordPlus.PhoenixMap'
        '/resource:src\phoenix\phoenix_101652.map,CordPlus.PhoenixMap101652'
        '/resource:src\phoenix\phoenix_101989.map,CordPlus.PhoenixMap101989'
    )
}

# Keep the lists explicit. Test fixtures never enter the installer by directory glob.
function Get-CompilationOptions([string]$Compiler) {
    $fx = Split-Path $Compiler
    $core = @(
        '/nologo', '/codepage:65001', '/platform:x64', '/optimize+', '/warnaserror+'
        'src\phoenix\Phoenix.cs', 'src\phoenix\Phoenix.SupportFiles.cs', 'src\phoenix\Phoenix.Processes.cs'
        'src\phoenix\Phoenix.Migration.cs', 'src\phoenix\Phoenix.Compatibility.cs', 'src\phoenix\Phoenix.Removal.cs'
        Get-PhoenixLayoutOptions
        'build\Version.g.cs'
    )
    $image = @('build\Settings.g.cs', 'build\101652\Settings.g.cs', 'build\101989\Settings.g.cs', 'build\102170\Settings.g.cs')
    $resources = @('/win32manifest:src\app.manifest', '/win32icon:build\CordPlus.ico')
    $updates = @(
        '/resource:build\Uninstall.exe,CordPlus.Remove'
        '/resource:src\ReleaseKey.txt,CordPlus.ReleaseKey'
        '/reference:System.Runtime.Serialization.dll', '/reference:System.Net.Http.dll'
        'src\updates\Updates.cs', 'src\updates\ReleasePackage.cs'
    )
    $view = @(
        '/reference:System.Windows.Forms.dll', '/reference:System.Drawing.dll'
        "/reference:$fx\WPF\PresentationFramework.dll", "/reference:$fx\WPF\PresentationCore.dll"
        "/reference:$fx\WPF\WindowsBase.dll", "/reference:$fx\System.Xaml.dll"
        '/resource:src\installer\Installer.xaml,CordPlus.View'
        '/resource:src\updates\UpdateNotice.xaml,CordPlus.Notice'
        '/resource:src\background\Editor.xaml,CordPlus.Background'
        'src\background\BackgroundEditor.cs', 'src\background\DiscordPreview.cs'
        'src\background\ClientLayout.cs'
        'src\background\Composition.cs', 'src\background\BackgroundSession.cs'
        '/resource:build\Logo.png,CordPlus.Logo', '/resource:assets\Phoenix.jpg,CordPlus.Backdrop'
        'src\installer\Program.cs', 'src\installer\Installer.cs', 'src\installer\Installer.Setup.cs'
        'src\installer\Installer.View.cs', 'src\installer\Installer.Motion.cs'
        'src\updates\UpdateNotice.cs', 'src\updates\UpdateMonitor.cs'
        'src\badges\Badges.cs', 'src\badges\BadgeProtocol.cs', 'src\badges\BadgeView.cs'
    )
    return @{
        Uninstaller = $resources + $core + $image + 'src\installer\Remove.cs'
        Installer = $resources + $core + $image + $updates + $view
        # UpdateTests supplies its own tiny Settings implementation.
        UpdateTests = $core + $updates + 'build\101652\Settings.g.cs' + 'build\101989\Settings.g.cs' + 'build\102170\Settings.g.cs' + '/define:CORDPLUS_TESTS'
        FileTests = $core + $image + $updates + '/define:CORDPLUS_TESTS'
    }
}
