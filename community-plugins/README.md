# Writing CordPlus plugins

Use the development build of CordPlus for the extended API. Build [Click Counter](../examples/ClickCounter.plugin.js) with the [interactive tutorial](https://cord.plus/plugins/api/). It covers settings, a live panel, saved progress, a notification and a local command. For a smaller starting point, try Dice Tray below. [ClearLinks](clear-links/ClearLinks.plugin.js) shows how to filter outgoing link parameters.

Write plain JavaScript in one UTF-8 `.plugin.js` file. CordPlus supplies `definePlugin` and `api`. You can write your own functions, keep state in closures and combine callbacks. There is no compilation step.

## Try it locally

Save this as `DiceTray.plugin.js`. Open **CordPlus → Plugins → Custom Plugins → + Add Plugin**, select the file and review its permissions. Install it, turn it on and open the gear menu. Roll the die or change the number of sides.

```js
// @id dice_tray
// @name Dice Tray
// @author Example
// @version 1.0.0
// @description Roll a die and keep a personal best.
// @permissions ui.panel,ui.actions,storage.local
// @range sides 2 100 20 Sides

const sides = api.settings.sides;
const key = "best";
let roll = 0;
let best = api.storage.get("sides", 0) === sides
    ? api.storage.get(key, 0) : 0;

function rollDie() {
    roll = Math.floor(Math.random() * sides) + 1;
    best = Math.max(best, roll);
    api.storage.set("sides", sides);
    api.storage.set(key, best);
}

definePlugin({
    panel() {
        return [
            "Last roll: " + (roll || "Ready"),
            {
                label: "Best: " + best + " / " + sides,
                progress: Math.round(100 * best / sides)
            }
        ];
    },
    actions: [
        { label: "Roll D" + sides, execute: rollDie },
        {
            label: "Reset",
            execute() {
                roll = best = 0;
                api.storage.remove(key);
            }
        }
    ]
});
```

## File format

Keep the six required header lines together at the start of the file. A blank line ends the header. Use a unique `@id` with 2–40 lowercase letters, digits or underscores, starting with a letter. Keep it when updating and increase the three-part `@version`. Separate permission names with commas and no spaces.

## Settings and panels

Declare up to 64 settings in total. Start each key with a lowercase letter. Use lowercase letters, digits and underscores, up to 31 characters. Read values from `api.settings` in your callbacks.

For a switch or a slider, add lines like these before the blank line. The three numbers set the minimum, maximum and default.

```js
// @setting pause true Pause outside Discord
// @range minutes 1 60 15 Session length in minutes
```

For more control, put a `settings` object inside your single `definePlugin({...})` call. This example needs `ui.panel`. Use distinct keys across both formats.

```js
settings: {
    title: { type: "text", label: "Title", default: "Today", tab: "View" },
    accent: { type: "color", label: "Color", default: "#7983F5", tab: "View" },
    mode: { type: "select", options: ["Full", "Compact"], tab: "View" },
    hints: { type: "toggle", default: true, tab: "View", section: "Help" },
    target: { type: "slider", min: 1, max: 100, default: 10, tab: "Goal" }
},
panel() {
    return [
        { type: "section", label: api.settings.title.slice(0, 60) },
        { label: "Goal", progress: 50, color: api.settings.accent }
    ];
}
```

Saving settings restarts the enabled script. Use **Export settings** for a JSON copy of preferences. **Import settings** checks the plugin ID and fields. Review the values and save to apply them. Private storage stays separate.

## Callbacks and permissions

Use `start()` to register actions and `stop()` for normal shutdown. Installation also runs a temporary isolated test. Keep `panel()`, `actions()` and link filtering synchronous. Use async callbacks for timers and HTTPS. Subscribe with `api.events.on(name, handler)` and call its return value to unsubscribe. `api.events.emit(name, value)` sends events only inside your plugin.

| Permission | What you can use |
| --- | --- |
| `ui.panel` | Return up to 64 rows from `panel()`. Use strings, sections, lists, tables or progress bars with integer percentages from 0 to 100. |
| `ui.actions` | Requires `ui.panel`. Return up to 32 buttons from `actions()` or provide a fixed array. Each button has a label, an execute function and an optional icon. |
| `ui.notifications` | `api.ui.toast(message)` or `api.ui.dialog(message)`. Allow 2.5 seconds between notices. |
| `ui.integrate` | Add native buttons, labels or message menu actions with `api.ui.addButton`, `api.ui.addBadge` and `api.contextMenu.add`. See [Native controls](#native-controls). |
| `ui.modify` | `api.ui.patchMessage(options)` changes colors and hides selected controls on the message toolbar. |
| `commands` | `api.commands.register({ name: "count", execute: add })` adds a command to **CordPlus → Plugins → Local commands**. Its callback receives the arguments as text. |
| `shortcuts` | `api.shortcuts.register("Ctrl+Shift+K", add)` while Discord has focus. Use Ctrl or Alt, optional Shift and one uppercase letter or digit. Discord may also handle that shortcut. |
| `timers` | Set `interval` in seconds and implement `onTick()`, or use `api.timers.after(seconds, fn)` and `.every(seconds, fn)`. Both return a cancel function. Use `await api.timers.sleep(seconds)` to wait. |
| `storage.local` | `api.storage.get(key, fallback)`, `.set(key, value)` and `.remove(key)`. Up to 256 values, including strings and serialized JSON up to 8192 characters each. Save objects again after editing a copy. |
| `network` | Declare up to eight exact lowercase hosts in a header such as `// @domains api.example.com`. Use `JSON.parse(await api.net.get(url))` for JSON endpoints. |
| `client.navigation` | `channelChange` and `guildChange` report the observed ID in `event.id`. |
| `client.messages` | `messageCreate` on first observation, including history, and `messageUpdate` on a changed edit timestamp. Read `id`, `channelId` and up to 4096 UTF-8 bytes of `text`. |
| `client.changes` | `messageEdit` and `messageDelete` report message and channel IDs from local cache changes. Multiple cached copies can emit the same change. |
| `client.builtins` | `builtinChange` reports the initial state and changes. Read `api.builtins.get(id)` for the name, availability and enabled state. |
| `client.profiles` | `userProfileOpen` gives the rendered profile ID. Redrawing a profile can repeat this event. |
| `client.voice` | `voiceJoin` and `voiceLeave` track local voice controls. |
| `client.theme` | `themeChange` reports the selected theme in `event.id`. |
| `client.info` | `api.client.version` and `api.client.uptime()` in seconds. |
| `client.window` | `api.client.window()` and `onWindowChange(state)`. State is `focused`, `background` or `minimized`. |
| `client.pluginCount` | `api.client.pluginCount()` and `onPluginCountChange(count)` give the number of active community plugins, including yours. |
| `links.inspect` | `onBeforeLinkSend(link)` sees only the domain and parameter names of eligible outgoing links. |
| `links.removeParams` | Includes inspection and adds `link.params.remove(name)`. Choose only one link permission. |

## Native controls

Try [Focus Message](../examples/FocusMessage.plugin.js). Right-click a message and choose **Mark this message**. Choose another message to move the mark or use **Clear mark** on the row to remove it. Only the local view changes.

| Call | Where it appears |
| --- | --- |
| `api.contextMenu.add("message", item)` | A group in the Phoenix message menu. |
| `api.ui.addButton(place, item)` | `message`, `members`, `profile`, `author`, `direct` (one-to-one DM) or CordPlus `settings`. |
| `api.ui.addBadge(place, item)` | A label on `members`, `profile`, `author` or `direct`. |
| `api.contextMenu.add("user", item)` | A button on the member row. The user context menu is still separate. |

Use `{label, onClick({id}) { /* ... */ }}` for actions and `{label}` for badges. Labels can use up to 48 UTF-16 units and 104 UTF-8 bytes including the icon. Set `targetId` to a decimal string for one message or user. Settings buttons receive an empty ID. Keep IDs as strings. Each call returns a handle. Use `handle.update({label:"Done"})`, `handle.update({visible:false})` or `handle.remove()`. Removal releases a registration and repeated removal returns false.

With `ui.modify`, call `api.ui.patchMessage({targetId:"42", stripe:"#987CFF", hideQuickReactions:true})`. Omitting `targetId` applies a rule to every ordinary message. Set `color` and `stripe` to six-digit hex colors or clear them with `null`. The toolbar also accepts `hideDelete` and `hideMore`. The same update and removal methods apply. Changes appear on the next render. Reopen an existing menu to see new entries.

Higher integer `priority` values come first (-1000 to 1000, default 0). The first matching color wins for each property. Hide requests combine. Each plugin can register 32 integrations, commands and shortcuts combined. The shared native limit is 64 registrations, including patches and badges, with up to 32 actions per message menu. Buttons registered for `chat`, `header`, `sidebar` and `channels` currently appear together under **CordPlus → Plugins → Plugin actions**. They receive an empty ID, as do `settings` buttons. Omit `targetId` for these placements.

### Run a local command

Open **CordPlus → Plugins** and search for `/count`. Under **Local commands**, check the plugin name next to the C⁺ mark, choose **Select**, enter any arguments (up to 4096 UTF-8 bytes) and click **Run locally**. The selected plugin receives the text. Discord's chat composer can send a message if you type the same command there. Local commands currently use their own field in settings.

Both `api.commands.register` and `api.shortcuts.register` return handles. Use `command.update({name:"total"})` or `shortcut.update({keys:"Ctrl+T"})` to change the trigger. Pass `execute` to replace the callback or `visible:false` to pause a registration. Call `remove()` to release its slot.

When a script fails, open the info icon on the disabled card to see the stage and reason for this session. Plugin management, panels under the gear and plugin notifications still use WPF.

## Observed data

Use `get(id)`, `current()` or `list()` on `api.messages` with `client.messages`, `api.users` with `client.profiles`, `api.channels` and `api.guilds` with `client.navigation`, or `api.builtins` with `client.builtins`. Each store holds up to 256 observations. A lookup can return `null`. Switching accounts clears these views on the next dispatch. Plugin variables and saved storage remain separate.

Events describe the local interface. Scrolling can skip messages. Server, voice and theme detection depends on which accessibility controls the focused Phoenix window exposes. An event may never fire on some builds.

## Limits and safety

Use one file up to 1 MiB. CordPlus supports 256 installed plugins and 32 enabled at once. Each runs in a separate Windows AppContainer without Node.js, DOM, runtime imports, direct file access or arbitrary Discord patches. Each script has its own supervisor. A crash, invalid output or timeout disables the affected script and removes its registrations. Keep callbacks short. A crash can skip `stop()`.

Review the code, permissions and exact domains before installing or updating. A plugin with message and network permissions could send visible text to an approved host. The broker supports HTTPS GET on port 443 to public IPv4 addresses. It accepts UTF-8 HTTP 200 responses up to 128 KiB, without redirects, cookies or custom headers. Allow 500 ms between calls and at most four pending requests.

## Submit a plugin

Place the file under `community-plugins/your-folder/Name.plugin.js`. Run `python tools/community_catalog.py` from the client root, then `python tools/community_catalog.py --check`. The generator reads headers without running scripts. It writes SHA-256 checksums, `catalog-index.json` and pages of 32 items, up to 1024 entries. It also writes a smaller `catalog.json` for earlier clients. Test runtime compatibility separately.

The catalog workflow targets `main`. Refresh the files locally during development. The client periodically checks metadata, reuses unchanged pages and downloads plugin code on request. Updates match by ID. Keep the installation source unchanged to preserve private storage.
