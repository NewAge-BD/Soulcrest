// Plans in links and in the browser's storage. Everything read from outside is checked field by field.
import { typeOf } from './gear.js';
import { skillOfKey, pointLimit, groupOf, createMap, manualRoute } from './boards.js';

export const GROUPS = ['normal', 'ariel', 'azphel', 'marchutan'];
export const emptyPlan = () => ({ build: { skills: {}, gear: {} }, sets: {}, cooldowns: {}, boards: { stats: {}, points: {}, manual: {} } });

const object = value => value !== null && typeof value === 'object' && !Array.isArray(value) ? value : {};
export const MAXIMUM_COOLDOWN = 3600;
/** Seconds with at most two decimals; null for anything else. */
export const cooldownOf = value => typeof value === 'number' && value >= 0 && value <= MAXIMUM_COOLDOWN ? Math.round(value * 100) / 100 : null;
const whole = (value, low, high) => Number.isInteger(value) && value >= low && value <= high;

/** Keeps only what the planner understands; null for an unknown class. */
export function cleanPlan(catalog, job, raw) {
    const owner = catalog.classes.find(c => c.id === job);
    if (!owner) return null;
    const plan = emptyPlan(), ids = new Set(owner.skills.map(s => s.id));
    const { build, sets, boards, cooldowns } = object(raw);
    for (const { id } of owner.skills) { const seconds = cooldownOf(object(cooldowns)[id]); if (seconds !== null) plan.cooldowns[id] = seconds; }
    for (const [id, pin] of Object.entries(object(object(build).skills))) {
        if (!ids.has(+id)) continue;
        const own = {};
        for (const [field, low, high] of [['target', 1, 40], ['ranks', 0, 9], ['board', 0, 4], ['arcana', 0, 12], ['gear', 0, 10]])
            if (whole(object(pin)[field], low, high)) own[field] = pin[field];
        if (Object.keys(own).length > 0) plan.build.skills[+id] = own;
    }
    for (const piece of [...catalog.active, ...catalog.passive]) {
        const gear = object(object(build).gear)[piece];
        if (!Array.isArray(gear?.lines) || gear.lines.length > 6) continue;
        const eligible = new Set(owner.skills.filter(s => s.active === catalog.active.includes(piece)).map(s => String(s.id)));
        const used = new Set();
        const line = value => {
            if (value === '' || value === '-') return value;
            if (typeof value !== 'string' || used.has(value) || !catalog.attributes.includes(value) && !eligible.has(value)) return '-';
            used.add(value);
            return value;
        };
        const item = catalog.items.find(([type, jobId, name]) => name === gear.item && type === typeOf(piece) && (jobId === '' || jobId === job));
        const lines = gear.lines.map(line);
        if (item) while (lines.length < item[4]) lines.push('-');
        plan.build.gear[piece] = { item: item ? gear.item : '', lines: item ? lines.slice(0, item[4]) : lines };
        if (gear.philosopher !== undefined && gear.philosopher !== null) plan.build.gear[piece].philosopher = line(gear.philosopher);
        const held = object(object(build).held)[piece];
        if (Array.isArray(held) && held.length <= 7) (plan.build.held ??= {})[piece] = held.map(id => ids.has(id) ? id : 0);
    }
    for (const card of catalog.cards) if (card.sets.some(s => s.id === object(sets)[card.id])) plan.sets[card.id] = sets[card.id];
    const keys = new Set(owner.boards.flatMap(b => b.nodes.map(n => catalog.kinds[n[3]].key)));
    for (const group of GROUPS) {
        const wanted = Object.entries(object(object(object(boards).stats)[group])).filter(([key, count]) => keys.has(key) && whole(count, 1, 200)
            && (group === 'normal' || skillOfKey(key) === null));
        if (wanted.length > 0) plan.boards.stats[group] = Object.fromEntries(wanted);
        const ids = object(object(boards).manual)[group], own = owner.boards.filter(b => groupOf(b.family) === group);
        if (Array.isArray(ids) && ids.length <= 2000 && own.length > 0) plan.boards.manual[group] = manualRoute(createMap(catalog, own), ids).ids;
        const points = object(object(boards).points)[group];
        if (whole(points, 0, 9999)) plan.boards.points[group] = Math.min(points, pointLimit(catalog, group));
    }
    return plan;
}

async function pipe(bytes, stream, limit = Infinity) {
    const reader = new Blob([bytes]).stream().pipeThrough(stream).getReader();
    const parts = [];
    let size = 0;
    for (let part = await reader.read(); !part.done; part = await reader.read()) {
        if ((size += part.value.length) > limit) { await reader.cancel(); throw new Error('size'); }
        parts.push(part.value);
    }
    return new Uint8Array(await new Blob(parts).arrayBuffer());
}

export async function encodePlan(job, plan) {
    const bytes = await pipe(new TextEncoder().encode(JSON.stringify({ v: 1, job, ...plan })), new CompressionStream('deflate-raw'));
    return btoa(String.fromCharCode(...bytes)).replaceAll('+', '-').replaceAll('/', '_').replace(/=+$/, '');
}

/** Null for anything that is not a complete plan link. */
export async function decodePlan(catalog, text) {
    try {
        if (text.length > 20000) return null;
        const bytes = Uint8Array.from(atob(text.replaceAll('-', '+').replaceAll('_', '/')), c => c.charCodeAt(0));
        const raw = JSON.parse(new TextDecoder().decode(await pipe(bytes, new DecompressionStream('deflate-raw'), 200000)));
        if (raw?.v !== 1) return null;
        const plan = cleanPlan(catalog, raw.job, raw);
        return plan && { job: raw.job, plan };
    } catch { return null; }
}
