// Runs only inside the isolated process. The C# host separately checks all
// requested operations, including when a script ignores this wrapper.
function createPlugin(grants, settings, saved, clientVersion, load) {
    let elapsed = 0, windowState, pluginCount;
    const allowed = name => grants.indexOf(name) !== -1;
    const api = { settings: Object.freeze(settings) };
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
            every: (seconds, fn) => schedule(seconds, fn, true)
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
    if (allowed("storage.local")) {
        const valid = key => typeof key === "string" && /^[a-z][a-z0-9_]{0,30}$/.test(key);
        api.storage = Object.freeze({
            get(key, fallback) {
                if (!valid(key)) throw Error("Invalid key");
                const item = saved[key];
                if (typeof item !== "string") return fallback;
                if (item[0] === "n") return Number(item.slice(1));
                if (item[0] === "b") return item === "b1";
                return item.slice(1);
            },
            set(key, value) {
                if (!valid(key)) throw Error("Invalid key");
                if (typeof value === "boolean") saved[key] = value ? "b1" : "b0";
                else if (typeof value === "number" && (value | 0) === value) saved[key] = "n" + value;
                else if (typeof value === "string" && value.length <= 128 && !/[\r\n]/.test(value)) saved[key] = "s" + value;
                else throw Error("Invalid value");
                if (Object.keys(saved).length > 16) throw Error("Storage limit exceeded");
            },
            remove(key) {
                if (valid(key)) delete saved[key];
            }
        });
    }

    function definePlugin(definition) {
        if (plugin || !definition || typeof definition !== "object")
            throw Error("Expected one plugin definition");
        plugin = definition;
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

    function dispatch(event, index, seconds, state, count) {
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
        const lines = [];
        if (event !== "stop") {
            if (plugin.panel) {
                const rows = plugin.panel();
                if (!Array.isArray(rows) || rows.length > 8) throw Error("Invalid panel");
                rows.forEach(row => {
                    if (typeof row === "string") lines.push("L:" + row);
                    else lines.push("P:" + row.progress + ":" + row.label);
                });
            }
            actions = typeof plugin.actions === "function" ? plugin.actions() : plugin.actions || [];
            if (!Array.isArray(actions) || actions.length > 4) throw Error("Invalid actions");
            actions.forEach(action => {
                if (typeof action.execute !== "function") throw Error("Invalid action");
                lines.push("A:" + action.label);
            });
        }
        if (api.storage) Object.keys(saved).forEach(key => lines.push("S:" + key + ":" + saved[key]));
        lines.unshift("T:" + (jobs.length ? 1 : interval));
        return lines.join("\n");
    }
    let nextTick = Date.now() + interval * 1000;
    return {link, dispatch};
}
