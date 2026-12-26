function Clear-PreviousInstallers {
    foreach ($old in Get-ChildItem -LiteralPath 'build' -File -Filter 'previous-installer-*.tmp') {
        if ($old.Name -notmatch '^previous-installer-([a-f0-9]{64})\.tmp$') { continue }
        try {
            if ((Get-FileHash -LiteralPath $old.FullName).Hash -eq $Matches[1]) {
                [IO.File]::Delete($old.FullName)
            }
        } catch [UnauthorizedAccessException], [IO.IOException] {
            Write-Verbose 'Previous installer is still in use. Cleanup will retry on the next build.'
        }
    }
}

function Update-ExplorerIcon([string]$Root, [string]$IconHash) {
    # Explorer can keep the old image across a replacement at the same path.
    # Request a shell refresh once per icon change, including the first clean build.
    $stamp = Join-Path $Root 'build\published-icon.sha256'
    $lastIcon = if (Test-Path -LiteralPath $stamp) { [IO.File]::ReadAllText($stamp) }
    if ($lastIcon -ne $iconHash) {
        $refresh = Join-Path $env:WINDIR 'System32\ie4uinit.exe'
        if (Test-Path -LiteralPath $refresh) {
            & $refresh -show | Out-Null
            if ($LASTEXITCODE -eq 0) { [IO.File]::WriteAllText($stamp, $iconHash) }
            else { Write-Warning 'Windows could not refresh the icon cache.' }
        }
    }
}

function Send-ExplorerChange([string]$Root, [string]$Installer, [bool]$Replacing) {
    if (-not ('CordPlus.Shell' -as [type])) {
        Add-Type -Namespace CordPlus -Name Shell -MemberDefinition @'
        [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet=System.Runtime.InteropServices.CharSet.Unicode)]
        public static extern void SHChangeNotify(int change, uint flags, string path, System.IntPtr unused);
'@
    }
    $eventId = if ($replacing) { 0x2000 } else { 0x0002 } # UPDATEITEM or CREATE
    [CordPlus.Shell]::SHChangeNotify($eventId, 0x1005, $installer, [IntPtr]::Zero)
    [CordPlus.Shell]::SHChangeNotify(0x1000, 0x1005, $Root, [IntPtr]::Zero) # UPDATEDIR
}

function Publish-Release([hashtable]$Release, [string]$ImageHash, [string]$IconHash) {
    $installer = $Release.Installer
    $staged = $Release.Staged
    # Remember the installed image for subsequent releases, including users
    # who skip versions. Never record the EXE download hash as a client hash.
    if ($imageHash -notin $Release.History) {
        Add-Content -Encoding Ascii -LiteralPath 'src\releases.txt' -Value "$imageHash $($Release.Label)"
    }
    if ((Get-Content -Raw build\101652\Settings.g.cs) -cnotmatch 'const string CordPlus = "([a-f0-9]{64})"') {
        throw 'Missing Phoenix 101652 installed image hash.'
    }
    $currentHash = $Matches[1]
    if ($currentHash -notin $Release.CurrentHistory) {
        Add-Content -Encoding Ascii -LiteralPath 'src\releases.txt' -Value "$currentHash $($Release.Label) 2.0.101652"
    }
    if ((Get-Content -Raw build\101989\Settings.g.cs) -cnotmatch 'const string CordPlus = "([a-f0-9]{64})"') {
        throw 'Missing Phoenix 101989 installed image hash.'
    }
    $latestHash = $Matches[1]
    if ($latestHash -notin $Release.LatestHistory) {
        Add-Content -Encoding Ascii -LiteralPath 'src\releases.txt' -Value "$latestHash $($Release.Label) 2.0.101989"
    }
    if ((Get-Content -Raw build\102170\Settings.g.cs) -cnotmatch 'const string CordPlus = "([a-f0-9]{64})"') {
        throw 'Missing Phoenix 102170 installed image hash.'
    }
    $stableHash = $Matches[1]
    if ($stableHash -notin $Release.StableHistory) {
        Add-Content -Encoding Ascii -LiteralPath 'src\releases.txt' -Value "$stableHash $($Release.Label) 2.0.102170"
    }
    # Publish only the validated build, next to build.ps1.
    $replacing = Test-Path -LiteralPath $installer -PathType Leaf
    if ($replacing) {
        # An open installer keeps its image locked. Give Windows an explicit backup
        # path instead of letting Replace leave an EXE~RF*.TMP beside the release.
        $previousHash = (Get-FileHash -LiteralPath $installer).Hash
        $backup = Join-Path $Release.Root "build\previous-installer-$previousHash.tmp"
        [IO.File]::Replace($staged, $installer, $backup)
    } else {
        [IO.File]::Move($staged, $installer)
    }
    Clear-PreviousInstallers
    Update-ExplorerIcon -Root $Release.Root -IconHash $IconHash
    Send-ExplorerChange -Root $Release.Root -Installer $installer -Replacing $replacing
    Get-FileHash -LiteralPath $installer | Format-List Path,Hash
}
