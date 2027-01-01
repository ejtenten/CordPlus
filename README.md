<p align="center">
  <a href="https://cord.plus/"><img src="assets/CordPlusSeparator.png" width="800" alt="CordPlus home"></a>
</p>

<h1 align="center">CordPlus</h1>

<p align="center">
  Manage plugins and customize Discord Phoenix with a lightweight Client.
</p>

<p align="center">
  <a href="https://cord.plus/">Website</a> ·
  <a href="#custom-plugins">Custom plugins</a> ·
  <a href="#build">Build from source</a> ·
  <a href="LICENSE">License</a>
</p>

<p align="center">
  <code>v0.7.3</code> <code>Windows x64</code> <code>C++ / C# / JavaScript</code>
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

## Build

- **System** - Windows x64, .NET Framework 4.8, PowerShell, and Python 3.11+.
- **Tools** - Visual Studio Build Tools with MSVC x64 and the Windows SDK with `fxc.exe`.
- **Inputs** - Each run creates `.work/` if needed and saves missing originals from the local Discord installation, preferring the CordPlus backup. Run `python tools/profiles.py --list` to see supported builds. You can also supply `.work/phoenix-2.0.<build>.original` manually.

<details>
<summary>Full build - create your own signing key</summary>

Use a separate checkout and a Windows account without an existing CordPlus signing key. Run these commands once in PowerShell.

```powershell
New-Item -ItemType Directory -Force .work | Out-Null
Move-Item .\src\ReleaseKey.txt .\.work\ReleaseKey.official.txt
.\tools\sign.ps1 -Initialize
```

Your public key goes in `src/ReleaseKey.txt`. Keep the private key in `%LOCALAPPDATA%\CordPlusBuild` secret.

</details>

From the project root, run the build in PowerShell.

```powershell
.\build.ps1
```

With some supported originals missing, the build creates an unsigned `build\CordPlus-local.exe` for the available profiles only. With all originals present, it requires a signing key and creates `CordPlus-0_7_3.exe` next to the script. Neither mode changes your Discord installation.

## Custom plugins

Build a plugin in one JavaScript file. Follow the [Click Counter tutorial](https://cord.plus/plugins/api/) and compare your code with the [complete example](examples/ClickCounter.plugin.js). See the [author guide](community-plugins/README.md) for permissions, events and catalog submissions.

Open **Plugins → Community Plugins** to browse the library. Use **Custom Plugins → + Add Plugin** for a local `.plugin.js` file or a direct HTTPS link. Review the code, requested permissions and any external domains before installing. Use the gear to customize a plugin or transfer its settings as JSON.

<<<<<<< HEAD
The development client supports up to 256 installed plugins and 32 active at once. Each runs in a separate Windows AppContainer. Plugins can build interactive panels, register local commands and shortcuts, respond to visible Discord activity and request data from approved HTTPS hosts. Some events depend on the accessibility controls exposed by Phoenix.
=======
Plugin authors only need to edit their <code>.plugin.js</code> file. GitHub Actions automatically updates <code>catalog.json</code> on <code>main</code>.
>>>>>>> 481b5c11f9c0746835dfaaef65729354ff7431e8

---

[CordPlus](https://cord.plus/) - ejten - [Non-commercial license](LICENSE)
