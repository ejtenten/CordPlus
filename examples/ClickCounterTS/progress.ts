const accent = assets.theme.match(/#[0-9a-f]{6}/i);

export function progress(count: number, goal: number): PluginRow {
    return { label: count + " / " + goal, progress: Math.min(100, Math.round(100 * count / goal)),
        color: accent ? accent[0] : "#FF997B" };
}
