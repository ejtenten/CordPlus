# CordPlus 0.6.5

CordPlus adds a plugin manager and customization options to Discord settings on Windows x64.

The installer checks compatibility, backs up the original `Discord.exe`, and installs a modified copy. Uninstalling CordPlus restores the original file.

## Build

- **System** - Windows x64, .NET Framework 4.8, PowerShell, and Python 3.11+.
- **Tools** - Visual Studio Build Tools with MSVC x64 and the Windows SDK with `fxc.exe`.
- **Inputs** - Run `python tools/profiles.py --list` to see the required builds (up to five). Copy each original `Discord.exe` to `.work/phoenix-2.0.<build>.original`.

<details>
<summary>First build - create your own signing key</summary>

Use a separate checkout and a Windows account without an existing CordPlus signing key. Run these commands once in PowerShell.

```powershell
Move-Item .\src\ReleaseKey.txt .\.work\ReleaseKey.official.txt
.\tools\sign.ps1 -Initialize
```

Your public key goes in `src/ReleaseKey.txt`. Keep the private key in `%LOCALAPPDATA%\CordPlusBuild` secret.

</details>

Run this command from the project root in PowerShell.

```powershell
.\build.ps1
```

The build creates `CordPlus-0_6_5.exe` next to the script and leaves your Discord installation untouched.

---

[CordPlus](https://cord.plus/) - ejten - [Non-commercial license](LICENSE)
