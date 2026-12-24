// Target soulbinds of one piece. Lines hold "" for automatic, "-" for no target, a stat name or a skill id.
import { linesOf, skillId } from './skills.js';

export const typeOf = piece => piece.replace(/[12]$/, '');
export const EMPTY = { item: '', lines: [] };

export function itemsFor(catalog, job, piece) {
    const type = typeOf(piece);
    return catalog.items.filter(([kind, owner]) => kind === type && (owner === '' || owner === job))
        .map(([, , name, grade, slots, level, icon]) => ({ name, grade, slots, level, image: `skill-gear/${icon}.png` }));
}

/** Items the class's strongest characters wear, most frequent first, then all others. */
export function itemsByUse(catalog, usage, job, piece) {
    const used = usage?.classes[job]?.types[typeOf(piece)], items = itemsFor(catalog, job, piece);
    const share = item => (used?.items[item.name] ?? 0) / Math.max(1, used?.pieces ?? 1);
    return { worn: items.filter(i => share(i) > 0).map(i => ({ ...i, share: share(i) })).sort((a, b) => b.share - a.share || b.level - a.level), others: items.filter(i => share(i) === 0) };
}

/**
 * Soulbinds as the class's strongest characters have them on average: as many automatic skill slots as they bind skills on
 * this piece, the rest with their most frequent attributes. A chosen item stays; an empty piece gets the most worn one.
 */
export function preset(catalog, usage, job, piece, gear = EMPTY) {
    const used = usage?.classes[job]?.types[typeOf(piece)];
    if (!used?.bound) return gear;
    const items = itemsFor(catalog, job, piece), item = items.find(i => i.name === gear.item) ?? itemsByUse(catalog, usage, job, piece).worn[0];
    if (!item) return gear;
    const extra = used.extra >= .5 || philosopherActive(gear), total = item.slots + (extra ? 1 : 0);
    const automatic = Math.min(total, Math.round(used.skills / used.lines * total));
    const lines = [...Object.keys(used.stats).slice(0, total - automatic), ...Array(automatic).fill('')];
    while (lines.length < total) lines.push('-');
    return { item: item.name, lines: lines.slice(0, item.slots), ...extra ? { philosopher: lines[item.slots] } : {} };
}

/** Changes a piece. Held automatic soulbinds stay where a line is still automatic. */
export function bind(build, piece, gear) {
    const next = { ...build, gear: { ...build.gear, [piece]: gear } };
    const held = build.held?.[piece];
    if (!held) return next;
    const lines = linesOf(gear);
    return { ...next, held: { ...build.held, [piece]: lines.length === held.length ? held.map((id, i) => lines[i] === '' ? id : 0) : [] } };
}

/** Resetting the targets keeps the soulbinds the plan chose for automatic slots. */
export const hold = (build, soulbinds) => ({
    ...build, held: Object.fromEntries(Object.entries(build.gear).filter(([piece]) => soulbinds[piece])
        .map(([piece, gear]) => [piece, linesOf(gear).map((line, i) => line === '' ? soulbinds[piece][i] ?? 0 : 0)]))
});
export const release = (build, skill) => !build.held ? build : {
    ...build, held: Object.fromEntries(Object.entries(build.held).map(([piece, ids]) => [piece, ids.map(id => id === skill ? 0 : id)]))
};

export const resize = (gear, count) => ({ ...gear, lines: Array.from({ length: count }, (_, i) => gear.lines[i] ?? '-') });
export const clear = gear => ({ item: gear.item, lines: gear.lines.map(() => '-') });

/** A normal slot holding the same target takes over the previous one, so nothing is planned twice. */
export function setPhilosopher(gear, target) {
    if (target === '' || target === '-') return { ...gear, philosopher: target };
    const previous = gear.philosopher ?? '-';
    return { item: gear.item, lines: gear.lines.map(line => line === target ? previous : line), philosopher: target };
}
export const philosopherActive = gear => (gear.philosopher ?? '-') !== '-';

/** Chance in percent of one roll on an empty slot to give the target. */
export function chance(catalog, type, target, skillCount) {
    if (skillId(target)) return skillCount > 0 ? 20 / skillCount : null;
    const weights = catalog.weights[type], weight = weights?.[target];
    if (weight === undefined) return null;
    return 80 * weight / Object.values(weights).reduce((a, b) => a + b, 0);
}
