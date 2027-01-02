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

Run `.\build.ps1` from the project root. Each run creates `.work/` if needed and caches missing originals from the local Discord installation. It prefers `Discord.exe.cordplus-original` when present. New Discord versions still require a matching source profile before they can be built.

All builds use the versioned filename `CordPlus-0_6_7.exe` next to the script. You only need the original for your supported Phoenix version. Without a release key the script creates a temporary signing key in memory, embeds its public part in the installer and verifies the result. This checks package integrity and does not authenticate the official publisher. You can skip the release setup below. Local builds leave Discord and `src/releases.txt` unchanged.

If you have the release key but only some supported originals, the script signs the local installer with that key.

<details>
<summary>Optional signed release - create your own signing key</summary>

Use a separate checkout and a Windows account without an existing CordPlus signing key. Run these commands once in PowerShell.

```powershell
New-Item -ItemType Directory -Force .work | Out-Null
Move-Item .\src\ReleaseKey.txt .\.work\ReleaseKey.official.txt
.\tools\sign.ps1 -Initialize
```

Your public key goes in `src/ReleaseKey.txt`. Keep the private key in `%LOCALAPPDATA%\CordPlusBuild` secret.

</details>

With all active originals and a matching signing key, the same command creates `CordPlus-0_6_7.exe` next to the script and records new installed image hashes in `src/releases.txt`.

---

[CordPlus](https://cord.plus/) - ejten - [Non-commercial license](LICENSE)
