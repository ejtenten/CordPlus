# Writing CordPlus plugins

Start with [ClearLinks](clear-links/ClearLinks.plugin.js) or the interactive example below. See the [full API reference](https://cord.plus/plugins/api/) for a second example using timers and Discord window events.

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

You can add up to eight settings before the blank line. Use a lowercase key of up to 31 characters starting with a letter. Digits and underscores are allowed after the first letter. Labels accept up to 55 characters.

```js
// @setting pause true Pause outside Discord
// @range minutes 1 60 15 Session length in minutes
```

Read them with `api.settings.pause` and `api.settings.minutes`. A slider uses minimum, maximum and default in that order. Saving changes restarts the enabled script.

## Callbacks and permissions

Call `definePlugin({...})` once. All callbacks are synchronous. Use `start()` to initialize state and `stop()` for normal shutdown. Installation also runs a temporary isolated test. Use `api.events.on(name, handler)` to subscribe and call its return value to unsubscribe. `api.events.emit(name, value)` sends events only inside your plugin.

| Permission | What you can use |
| --- | --- |
| `ui.panel` | `panel()` returns up to eight strings or `{ label, progress }` rows. Progress is an integer from 0 to 100. |
| `ui.actions` | Requires `ui.panel`. Return up to four `{ label, execute }` buttons from `actions()` or provide a fixed array. |
| `timers` | Set `interval` in seconds and implement `onTick()`, or use `api.timers.after(seconds, fn)` and `api.timers.every(seconds, fn)`. Both return a cancel function. |
| `storage.local` | `api.storage.get(key, fallback)`, `.set(key, value)` and `.remove(key)`. Up to 16 booleans, signed 32-bit integers or strings of up to 128 characters. |
| `client.info` | `api.client.version` and `api.client.uptime()` in seconds. |
| `client.window` | `api.client.window()` and `onWindowChange(state)`. State is `focused`, `background` or `minimized`. |
| `client.pluginCount` | `api.client.pluginCount()` and `onPluginCountChange(count)` give the number of active community plugins, including yours. |
| `links.inspect` | `onBeforeLinkSend(link)` sees only the domain and parameter names of eligible outgoing links. |
| `links.removeParams` | Includes inspection and adds `link.params.remove(name)`. Choose only one link permission. |

Scripts run separately in Windows AppContainers. No Node.js, DOM, imports, file access API, network API or arbitrary Discord patches are provided. Treat third-party scripts as untrusted. Check the code and permissions on every install or update. Keep callbacks short. Invalid output, a timeout or excessive memory usage can disable your plugin.

## Submit a plugin

Place the file under `community-plugins/your-folder/Name.plugin.js`. The catalog generator reads the header without running the script. It computes the file checksum and updates `catalog.json` automatically on `main`. On a development branch, run `python tools/community_catalog.py` from the project root and check it with `python tools/community_catalog.py --check`. The client checks metadata periodically and downloads code only on request.
