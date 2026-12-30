import { progress } from "./progress";

let count = api.storage.get("count", 0);
function change(value: number) {
    count = value;
    api.storage.set("count", value);
}

definePlugin({
    settings: { goal: { type: "slider", label: "Goal", min: 1, max: 100, default: 10 } },
    start() {
        api.ui.addButton("settings", { label: "Count +1", onClick: () => change(count + 1) });
    },
    panel() { return [progress(count, Number(api.settings.goal))]; },
    actions: [
        { label: "+1", execute: () => change(count + 1) },
        { label: "Reset", execute: () => change(0) }
    ]
});
