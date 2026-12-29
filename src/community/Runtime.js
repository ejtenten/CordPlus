// Runs only inside the isolated process. The C# host separately checks all
// requested operations, including when a script ignores this wrapper.
function createPlugin(grants, settings, saved, clientVersion, fields, load) {
    let elapsed = 0, windowState, pluginCount;
    const allowed = name => grants.indexOf(name) !== -1;
    const api = { settings };
    const controls = [], requests = [], bindings = [];
    const pending = Object.create(null);
    let requestId = 0, sentBindings = 0;
    function bind(placement, item) {
        const run = item.onClick || item.execute;
        if (typeof run !== "function" || bindings.length >= 32) throw Error("Invalid action");
        bindings.push({placement, label: item.label || item.tooltip || item.name,
            icon: item.icon, key: item.id || item.name, run});
    }
    function send(type, value) {
        if (requests.length >= 16) throw Error("Too many requests");
        requests.push({type, value: String(value)});
    }
    const ui = {};
    if (allowed("ui.integrate")) {
        ui.addChatButton = item => bind("chat", item);
        ui.addButton = (placement, item) => bind(placement, item);
        api.contextMenu = Object.freeze({add: (target, item) => bind(target + "Menu", item)});
    }
    if (allowed("commands")) api.commands = Object.freeze({register: item => bind("command", item)});
    if (allowed("shortcuts")) api.shortcuts = Object.freeze({
        register: (keys, run) => bind("shortcut", {label: keys, execute: run})
    });
    if (allowed("ui.notifications")) {
        ui.toast = message => send("toast",message);
        ui.dialog = message => send("dialog",message);
    }
    api.ui = Object.freeze(ui);
    if (allowed("network")) api.net = Object.freeze({
        get(url) {
            return new Promise((resolve,reject) => {
                if (Object.keys(pending).length >= 4) throw Error("Too many requests");
                send("get",url);
                const id = String(++requestId);
                requests[requests.length-1].key = id;
                pending[id] = {resolve,reject};
            });
        }
    });
    let plugin;
    // Local events let independent parts of a plugin communicate. Only the
    // host dispatches real client state, filtered by the declared grants.
    const listeners = Object.create(null);
    function on(name, fn) {
        if (typeof fn !== "function" || typeof name !== "string") throw Error("Invalid listener");
        const group = listeners[name] || (listeners[name] = []);
        group.push(fn);
        return function unsubscribe() {
            const index = group.indexOf(fn);
            if (index >= 0) group.splice(index, 1);
        };
    }
    function emit(name, value) {
        if (listeners[name]) listeners[name].slice().forEach(fn => fn(value));
    }
    api.events = Object.freeze({on, emit});
    const jobs = [];
    function schedule(seconds, fn, repeat) {
        if ((seconds | 0) !== seconds || seconds < 1 || seconds > 86400 ||
            typeof fn !== "function" || jobs.length >= 16) throw Error("Invalid timer");
        const job = {seconds, fn, repeat, due: Date.now() + seconds * 1000};
        jobs.push(job);
        return function cancel() {
            const index = jobs.indexOf(job);
            if (index >= 0) jobs.splice(index, 1);
        };
    }
    if (allowed("timers")) {
        api.timers = Object.freeze({
            after: (seconds, fn) => schedule(seconds, fn, false),
            every: (seconds, fn) => schedule(seconds, fn, true),
            sleep: seconds => new Promise(resolve => schedule(seconds, resolve, false))
        });
    }
    const writable = allowed("links.removeParams");
    const client = {};
    if (allowed("client.info")) {
        client.version = clientVersion;
        client.uptime = () => elapsed;
    }
    if (allowed("client.window")) client.window = () => windowState;
    if (allowed("client.pluginCount")) client.pluginCount = () => pluginCount;
    if (Object.keys(client).length) api.client = Object.freeze(client);
    let dirty = Object.create(null);
    if (allowed("storage.local")) {
        const valid = key => typeof key === "string" && /^[a-z][a-z0-9_]{0,30}$/.test(key);
        api.storage = Object.freeze({
            get(key, fallback) {
                if (!valid(key)) throw Error("Invalid key");
                const item = saved[key];
                if (typeof item !== "string") return fallback;
                if (item[0] === "j") return JSON.parse(item.slice(1));
                if (item[0] === "n") return Number(item.slice(1));
                if (item[0] === "b") return item === "b1";
                return item.slice(1);
            },
            set(key, value) {
                if (!valid(key)) throw Error("Invalid key");
                if (typeof saved[key] !== "string" && Object.keys(saved).length >= 256)
                    throw Error("Storage limit exceeded");
                const before = saved[key];
                if (typeof value === "number" && !isFinite(value)) throw Error("Invalid value");
                if (typeof value === "boolean") saved[key] = value ? "b1" : "b0";
                else if (typeof value === "number" && (value | 0) === value) saved[key] = "n" + value;
                else if (typeof value === "string" && value.length <= 8192 && !/[\r\n]/.test(value)) saved[key] = "s" + value;
                else if (typeof value === "object" || typeof value === "number" || typeof value === "string") {
                    const json = JSON.stringify(value).replace(/\u2028/g,"\\u2028").replace(/\u2029/g,"\\u2029");
                    if (json.length > 8192) throw Error("Invalid value");
                    saved[key] = "j" + json;
                } else throw Error("Invalid value");
                if (saved[key] !== before) dirty[key] = true;
            },
            remove(key) {
                if (valid(key) && typeof saved[key] === "string") { delete saved[key]; dirty[key] = true; }
            }
        });
    }

    function definePlugin(definition) {
        if (plugin || !definition || typeof definition !== "object")
            throw Error("Expected one plugin definition");
        plugin = definition;
        Object.keys(plugin.settings || {}).forEach(key => {
            if (Object.prototype.hasOwnProperty.call(settings,key)) throw Error("Duplicate setting");
            const spec = plugin.settings[key];
            const type = spec.type;
            const options = spec.options || [];
            let value = Object.prototype.hasOwnProperty.call(fields,key) ? fields[key] : undefined;
            if (type === "slider" && !/^-?\d+$/.test(value)) value = undefined;
            if (type === "toggle" && value !== "true" && value !== "false") value = undefined;
            if (type === "select" && options.indexOf(value) < 0) value = undefined;
            if (type === "color" && !/^#[0-9a-f]{6}$/i.test(value)) value = undefined;
            if (value === undefined) value = spec.default === undefined ?
                (type === "select" ? options[0] : type === "color" ? "#5865F2" : "") : spec.default;
            if (type === "toggle") value = String(value) === "true";
            if (type === "slider") value = Math.max(spec.min,Math.min(spec.max,Number(value || 0)));
            settings[key] = value;
            controls.push({key, type, options, value:String(value), label:spec.label || key,
                tab:spec.tab, section:spec.section, min:spec.min, max:spec.max});
        });
        Object.freeze(settings);
    }

    load(Object.freeze(api), definePlugin);
    if (!plugin) throw Error("Missing definePlugin");
    if (plugin.onWindowChange && !client.window) throw Error("Missing client.window");
    if (plugin.onPluginCountChange && !client.pluginCount) throw Error("Missing client.pluginCount");
    if ((writable || allowed("links.inspect")) !== (typeof plugin.onBeforeLinkSend === "function"))
        throw Error("Link permissions must match onBeforeLinkSend");
    if (plugin.panel && !allowed("ui.panel")) throw Error("Missing ui.panel");
    let actions = [];
    if (plugin.actions && !allowed("ui.actions")) throw Error("Missing ui.actions");
    const interval = plugin.interval || 0;
    if (interval || plugin.onTick) {
        if (!allowed("timers") || typeof plugin.onTick !== "function" ||
            (interval | 0) !== interval || interval < 1 || interval > 3600)
            throw Error("Invalid timer");
    }

    function link(domain, keys, seconds) {
        elapsed = seconds;
        const deleted = Object.create(null);
        const params = {
            keys: () => keys.slice(),
            has: name => keys.indexOf(name) !== -1
        };
        if (writable) params.remove = name => { deleted[name] = true; };
        plugin.onBeforeLinkSend({
            domain,
            matchesDomain: name => name === domain || domain.slice(-name.length - 1) === "." + name,
            params
        });
        return keys.map(key => deleted[key] ? "1" : "0").join("");
    }

    let stopped = false;
    function dispatch(event, index, seconds, state, count, data) {
        stopped = event === "stop";
        if (event === "response") {
            const item = pending[String(index)];
            if (!item) throw Error("Unknown request");
            delete pending[String(index)];
            if (data[0] === "+") item.resolve(data.slice(1));
            else item.reject(Error(data.slice(1)));
        }
        elapsed = seconds;
        const oldWindow = windowState, oldCount = pluginCount;
        windowState = ["background", "focused", "minimized"][state];
        pluginCount = count;
        if (event === "start") {
            if (plugin.start) plugin.start();
            emit("start");
        }
        if (event !== "start" && event !== "stop") {
            if (client.window && windowState !== oldWindow) {
                if (plugin.onWindowChange) plugin.onWindowChange(windowState);
                emit("windowChange", windowState);
            }
            if (client.pluginCount && pluginCount !== oldCount) {
                if (plugin.onPluginCountChange) plugin.onPluginCountChange(count);
                emit("pluginCountChange", count);
            }
        }
        if (event === "stop") {
            emit("stop");
            if (plugin.stop) plugin.stop();
        }
        if (event === "tick") {
            const now = Date.now();
            jobs.slice().forEach(job => {
                const position = jobs.indexOf(job);
                if (position < 0 || job.due > now) return;
                if (!job.repeat) jobs.splice(position, 1);
                else job.due = now + job.seconds * 1000;
                job.fn();
            });
            if (interval && now >= nextTick) {
                nextTick = now + interval * 1000;
                plugin.onTick();
            }
        }
        if (event === "action") actions[index].execute.call(plugin);
        if (event === "binding") {
            const action = bindings[index];
            if (action) action.run(action.placement === "command" ? data : {id:data});
        }
        if (event === "client") {
            const payload = JSON.parse(data);
            emit(payload.name, payload);
        }
    }
    function frame() {
        const lines = [];
        controls.splice(0).forEach(item => lines.push("D:" + JSON.stringify(item)));
        if (!stopped) {
            if (plugin.panel) {
                const rows = plugin.panel();
                if (!Array.isArray(rows) || rows.length > 64) throw Error("Invalid panel");
                rows.forEach(row => {
                    if (typeof row === "string") lines.push("L:" + row);
                    else if (row.color && row.progress !== undefined)
                        lines.push("R:" + JSON.stringify({type:"progress", label:row.label, progress:row.progress, color:row.color}));
                    else if (row.type) lines.push("R:" + JSON.stringify(row));
                    else lines.push("P:" + row.progress + ":" + row.label);
                });
            }
            actions = typeof plugin.actions === "function" ? plugin.actions() : plugin.actions || [];
            if (!Array.isArray(actions) || actions.length > 32) throw Error("Invalid actions");
            actions.forEach(action => {
                if (typeof action.execute !== "function") throw Error("Invalid action");
                if (action.icon) lines.push("I:" + JSON.stringify({icon:action.icon,label:action.label}));
                else lines.push("A:" + action.label);
            });
        }
        // Bindings are append-only for this worker's lifetime.
        while (sentBindings < bindings.length)
            lines.push("B:" + JSON.stringify(bindings[sentBindings++]));
        requests.splice(0).forEach(item => lines.push("Q:" + JSON.stringify(item)));
        // Send only changed keys. Removals precede additions at the 256-key boundary.
        const keys = Object.keys(dirty);
        keys.forEach(key => { if (typeof saved[key] !== "string") lines.push("E:" + key); });
        keys.forEach(key => { if (typeof saved[key] === "string") lines.push("S:" + key + ":" + saved[key]); });
        dirty = Object.create(null);
        lines.unshift("T:" + (jobs.length ? 1 : interval));
        return lines.join("\n");
    }
    let nextTick = Date.now() + interval * 1000;
    return {link, dispatch, frame};
}
