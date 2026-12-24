// Which levels a skill can still have on the six cards beside the fixed wishes. Same rules as the app's ArcanaCalculator.
const fits = (slots, ups) => slots <= 4 && ups <= 5 && 5 - ups <= 3 * (4 - slots);

export function allowedLevels(catalog, job, goals) {
    const skills = catalog.classes.find(c => c.id === job).skills;
    const cache = new Map(), result = {};
    if (!possible(skills, goals)) return null;
    for (const { id, card } of skills) {
        const key = card + ':' + (goals[id] ?? -1);
        if (!cache.has(key)) cache.set(key, Array.from({ length: 13 }, (_, level) => level).filter(level => possible(skills, { ...goals, [id]: level })));
        result[id] = cache.get(key);
    }
    return result;
}

function possible(skills, goals) {
    const total = Object.values(goals).reduce((a, b) => a + b, 0);
    if (total > 54 || total + 12 * (skills.length - Object.keys(goals).length) < 54) return false;
    const free = [0, 0, 0, 0, 0, 0];
    for (const { id, card } of skills) if (goals[id] === undefined) { free[card]++; free[0]++; free[5]++; }
    const targets = skills.filter(s => goals[s.id] > 0).sort((a, b) => a.card - b.card || goals[b.id] - goals[a.id] || a.id - b.id);
    for (const card of [1, 2, 3, 4]) if (free[card] < 4 && !targets.some(t => t.card === card)) return false;
    const failed = new Set();
    // Slots and extra levels used on Chalice (c), Scale (s) and the skill group's own card (l).
    const search = (index, cs, cu, ss, su, ls, lu) => {
        if (index === targets.length) return cs + free[0] >= 4 && ss + free[5] >= 4;
        const key = (((((index * 5 + cs) * 6 + cu) * 5 + ss) * 6 + su) * 5 + ls) * 6 + lu;
        if (failed.has(key)) return false;
        failed.add(key);
        const { id, card } = targets[index], goal = goals[id];
        const last = index + 1 === targets.length || targets[index + 1].card !== card;
        for (let l = Math.min(4, goal); l >= Math.max(0, goal - 8); l--) {
            const nls = ls + (l > 0), nlu = lu + Math.max(0, l - 1);
            if (!fits(nls, nlu) || last && nls + free[card] < 4) continue;
            for (let c = Math.min(4, goal - l); c >= Math.max(0, goal - l - 4); c--) {
                const s = goal - l - c;
                const ncs = cs + (c > 0), ncu = cu + Math.max(0, c - 1), nss = ss + (s > 0), nsu = su + Math.max(0, s - 1);
                if (fits(ncs, ncu) && fits(nss, nsu) && search(index + 1, ncs, ncu, nss, nsu, last ? 0 : nls, last ? 0 : nlu)) return true;
            }
        }
        return false;
    };
    return search(0, 0, 0, 0, 0, 0, 0);
}
