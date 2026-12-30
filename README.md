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

The build creates `CordPlus-0_7_3.exe` next to the script and leaves your Discord installation untouched.

## Custom plugins

Build a plugin in one JavaScript file. Follow the [Click Counter tutorial](https://cord.plus/plugins/api/) and compare your code with the [complete example](examples/ClickCounter.plugin.js). See the [author guide](community-plugins/README.md) for permissions, events and catalog submissions.

Open **Plugins → Community Plugins** to browse the library. Use **Custom Plugins → + Add Plugin** for a local `.plugin.js` file or a direct HTTPS link. Review the code, requested permissions and any external domains before installing. Use the gear to customize a plugin or transfer its settings as JSON.

The development client supports 256 installed plugins and 32 active at once. Each active script runs in its own Windows AppContainer with a separate supervisor. If a callback crashes or times out, CordPlus disables that script and retires its controls. Other scripts keep running. Open the info icon on the disabled card for the stage and reason. Those details last for the current session.

[Focus Message](examples/FocusMessage.plugin.js) adds a native message menu item, highlights the selected message and adds an inline button to clear the mark. Plugins can also add buttons or badges to member rows, profiles, authors and one-to-one DMs. Open **CordPlus → Plugins → Plugin actions** for buttons registered for chat, the header, the sidebar or the channel list. Under **Local commands**, select a command, enter optional arguments and click **Run locally**. Typing in Discord's chat composer can send the text as a message.

Plugin management, panels under the gear, plugin notifications and the background editor still use WPF.

For TypeScript, see [Click Counter TS](examples/ClickCounterTS). The builder produces a single JavaScript file. For catalog submissions, update the plugin file and its version. The catalog workflow regenerates metadata on `main`. See the [author guide](community-plugins/README.md) for permissions and limits.

---

[CordPlus](https://cord.plus/) - ejten - [Non-commercial license](LICENSE)
