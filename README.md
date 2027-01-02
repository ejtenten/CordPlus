<p align="center">
  <a href="https://cord.plus/"><img src="assets/CordPlusSeparator.png" width="800" alt="CordPlus home"></a>
</p>

<h1 align="center">CordPlus</h1>

<p align="center">
  Manage plugins and customize Discord Phoenix with a lightweight Client.
</p>

<p align="center">
  <a href="https://cord.plus/">Website</a> ·
  <a href="#build">Build from source</a> ·
  <a href="LICENSE">License</a>
</p>

<p align="center">
  <code>v0.6.7</code> <code>Windows x64</code> <code>C++ / C#</code>
</p>

<p align="center">
  <a href="assets/screenshots/plugins.png"><img src="assets/screenshots/plugins.png" width="720" alt="CordPlus plugin manager with search, favorites and plugin switches"></a>
</p>

<details>
<summary>More screenshots</summary>

<p align="center">
  <a href="assets/screenshots/chat.png"><img src="assets/screenshots/chat.png" width="48%" alt="Discord chat with a custom background, edit history and device indicators"></a>
  &nbsp;
  <a href="assets/screenshots/installer.png"><img src="assets/screenshots/installer.png" width="48.72%" alt="CordPlus installer ready to install on Windows"></a>
</p>

</details>

The installer checks compatibility, backs up `Discord.exe`, and installs a modified copy. Uninstalling CordPlus restores the original file.

## Build

- **System** - Windows x64, .NET Framework 4.8, PowerShell, and Python 3.11+.
- **Tools** - Visual Studio Build Tools with MSVC x64 and the Windows SDK with `fxc.exe`.
- **Inputs** - Install a supported Windows x64 Discord Phoenix version or provide its original executable in `.work/phoenix-2.0.<build>.original`. Run `python tools/profiles.py --list` for supported filenames.

Open PowerShell or Command Prompt in the project folder and run

```powershell
.\build.cmd
```

If you used **Download ZIP**, Windows may mark the PowerShell scripts as downloaded. Review the listed files and enter `y` only if you trust the source. This unblocks just those scripts in the extracted folder. The launcher respects configured PowerShell policies. If none is configured, it uses `RemoteSigned` for this process only.

The build caches original files from the local Discord installation in `.work/` and writes `CordPlus-X_X_X.exe` to the project folder. For custom options, run `.\build.ps1` directly from PowerShell.

<details>
<summary>Optional signed release - create your own signing key</summary>

```powershell
New-Item -ItemType Directory -Force .work | Out-Null
Move-Item .\src\ReleaseKey.txt .\.work\ReleaseKey.official.txt
.\tools\sign.ps1 -Initialize
```

Your public key goes in `src/ReleaseKey.txt`. Keep the private key in `%LOCALAPPDATA%\CordPlusBuild` secret.

</details>

With all active originals and a matching signing key, the build also records new installed image hashes in `src/releases.txt`.

---

[CordPlus](https://cord.plus/) - ejten - [Non-commercial license](LICENSE)
