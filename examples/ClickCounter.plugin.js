// @id click_counter
// @name Click Counter
// @author Example
// @version 1.1.0
// @description Count clicks toward a personal goal.
// @permissions ui.panel,ui.actions,storage.local,ui.notifications,commands

let count = api.storage.get("count", 0);

function update(next) {
    const goal = api.settings.goal;
    if (count < goal && next >= goal) {
        api.ui.toast("Goal reached!");
    }
    count = next;
    api.storage.set("count", count);
}

function add() {
    update(count + api.settings.step);
}

definePlugin({
    settings: {
        step: { type: "slider", label: "Clicks per press",
            min: 1, max: 10, default: 1, tab: "Counter" },
        goal: { type: "slider", label: "Goal",
            min: 1, max: 100, default: 10, tab: "Counter" },
        title: { type: "text", label: "Counter name",
            default: "Clicks", tab: "Style", section: "Appearance" },
        accent: { type: "color", label: "Progress color",
            default: "#7983F5", tab: "Style" },
        display: { type: "select", label: "Show",
            options: ["Progress", "Number"], tab: "Style" },
        details: { type: "toggle", label: "Show breakdown",
            default: false, tab: "Style" }
    },
    start() {
        api.commands.register({ name: "count", execute: add });
    },
    panel() {
        const s = api.settings;
        const label = s.title.slice(0, 60) + ": " + count + " / " + s.goal;
        const percent = Math.min(100, Math.round(100 * count / s.goal));
        const rows = [s.display === "Progress"
            ? { label, progress: percent, color: s.accent }
            : label];
        if (s.details) {
            rows.push({ type: "table", rows: [
                ["Step", "Remaining"],
                [String(s.step), String(Math.max(0, s.goal - count))]
            ] });
        }
        return rows;
    },
    actions() {
        return [
            { icon: "add", label: String(api.settings.step), execute: add },
            { label: "Reset", execute() { update(0); } }
        ];
    }
});
