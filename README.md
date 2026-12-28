<p align="center">
  <a href="https://cord.plus/"><img src="assets/CordPlusSeparator.png" width="800" alt="CordPlus home"></a>
</p>

<h3 align="center">CordPlus</h3>

<p align="center">
  <img src="assets/CordPlusDivider.svg" width="800" alt="">
</p>

<p align="center">
  Manage plugins and customize Discord Phoenix with a lightweight Client.
</p>

<p align="center">
  <a href="https://cord.plus/">Website</a> ·
  <a href="#build">Build from source</a> ·
  <a href="LICENSE">License</a>
</p>

<p align="center">
  <code>v0.6.5</code> <code>Windows x64</code> <code>C++ / C#</code>
</p>

<p align="center">
  <a href="assets/screenshots/plugins.png"><img src="assets/screenshots/plugins.png" width="720" alt="CordPlus plugin manager with search, favorites and plugin switches"></a>
</p>

<details>
<summary>More screenshots - Discord chat and installer</summary>

<p align="center">
  <a href="assets/screenshots/chat.png"><img src="assets/screenshots/chat.png" width="48%" alt="Discord chat with a custom background, edit history and device indicators"></a>
  &nbsp;
  <a href="assets/screenshots/installer.png"><img src="assets/screenshots/installer.png" width="48.72%" alt="CordPlus installer ready to install on Windows"></a>
</p>

</details>

The installer checks compatibility, backs up `Discord.exe`, and installs a modified copy. Uninstalling CordPlus restores the original file.

#### Build

<p align="center">
  <img src="assets/CordPlusDivider.svg" width="800" alt="">
</p>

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

From the project root, run the build in PowerShell.

```powershell
.\build.ps1
```

The build creates `CordPlus-0_6_5.exe` next to the script and leaves your Discord installation untouched.

<p align="center">
  <img src="assets/CordPlusDivider.svg" width="800" alt="">
</p>

[CordPlus](https://cord.plus/) - ejten - [Non-commercial license](LICENSE)
