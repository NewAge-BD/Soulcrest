// The skill planner's model: skill points, board levels, Arcana cards and soulbinds that meet all targets together.
// A build is { skills: { id: { target, ranks, board, arcana, gear } }, gear: { piece: { item, lines, philosopher } }, held }.
// Lines hold "" for automatic, "-" for unused, a stat name or a skill id, as in the app.
import { minimize } from './milp.js';

const CARDS = 6, UNIVERSAL = [0, 5];
const has = value => value !== undefined && value !== null;

export const linesOf = gear => has(gear.philosopher) ? [...gear.lines, gear.philosopher] : gear.lines;
export const skillId = line => /^\d+$/.test(line ?? '') ? +line : 0;
export const pinOf = (build, id) => build.skills[id] ?? {};
const cost = rank => Math.max(rank, 2 * rank - 3, 4 * rank - 15);

function validPin(pin) {
    const inside = (value, low, high) => !has(value) || Number.isInteger(value) && value >= low && value <= high;
    return inside(pin.target, 1, 40) && inside(pin.ranks, 0, 9) && inside(pin.board, 0, 4) && inside(pin.arcana, 0, 12) && inside(pin.gear, 0, 10);
}

/** Null when the inputs contradict each other. mode: undefined, { total: id } or { arcana: id }. */
export function solveSkills(catalog, job, build, mode = {}, options = {}) {
    const skills = catalog.classes.find(c => c.id === job)?.skills;
    if (!skills) return null;
    const known = new Map(skills.map(s => [s.id, s]));
    if (Object.entries(build.skills).some(([id, pin]) => !known.has(+id) || !pin || !validPin(pin))) return null;
    const free = mode.total ?? mode.arcana;

    const model = { lo: [], hi: [], cost: [], integer: [], rows: [] };
    const variable = (hi, integer = true, price = 0) => {
        model.lo.push(0); model.hi.push(hi); model.integer.push(integer); model.cost.push(price);
        return model.lo.length - 1;
    };
    const row = (index, value, lo, hi, whole = false) => model.rows.push({ index, value, lo, hi, whole });
    const ones = list => list.map(() => 1);

    // Each card shows four different skills with nine levels: one for the slot, up to three more on top.
    const slots = [];
    const arcanaOf = new Map(skills.map(s => [s.id, []]));
    for (let card = 0; card < CARDS; card++) {
        const here = skills.filter(s => s.card === card || UNIVERSAL.includes(card)).map(s => {
            const slot = { card, id: s.id, on: variable(1), more: variable(3) };
            row([slot.more, slot.on], [-1, 3], 0, 3);
            arcanaOf.get(s.id).push(slot.on, slot.more);
            return slot;
        });
        row(here.map(s => s.on), ones(here), 4, 4);
        row(here.map(s => s.more), ones(here), 5, 5);
        slots.push(...here);
    }

    const pieces = [];
    const fixed = new Map(), optional = new Map(skills.map(s => [s.id, []]));
    for (const key of Object.keys(build.gear).sort()) {
        const item = build.gear[key], active = catalog.active.includes(key);
        if (!active && !catalog.passive.includes(key) || !Array.isArray(item?.lines) || item.lines.length > 6) return null;
        const lines = linesOf(item);
        const chosen = lines.filter(l => l !== '' && l !== '-' && l !== 'Other');
        if (new Set(chosen).size !== chosen.length) return null;
        const eligible = skills.filter(s => s.active === active).map(s => s.id);
        const pinned = lines.map(skillId);
        if (lines.some((l, i) => l !== '' && l !== '-' && !catalog.attributes.includes(l) && !eligible.includes(pinned[i]))) return null;
        const saved = build.held?.[key];
        const held = lines.map((l, i) => saved?.length === lines.length && l === '' && eligible.includes(saved[i]) && !pinned.includes(saved[i]) ? saved[i] : 0);
        for (const id of pinned) if (id) fixed.set(id, (fixed.get(id) ?? 0) + 1);
        const capacity = lines.filter(l => l === '').length, choices = new Map();
        if (capacity > 0) {
            for (const id of eligible) {
                const pin = pinOf(build, id);
                if (pinned.includes(id) || !(id === free || has(pin.target) || pin.gear > 0 || held.includes(id))) continue;
                // Keeping a held soulbind outweighs any saving, but it still gives way to an input that needs the slot.
                const v = variable(1, true, free ? 0 : held.includes(id) ? -999 : 1);
                choices.set(id, v);
                optional.get(id).push(v);
            }
            if (choices.size > capacity) row([...choices.values()], ones([...choices]), 0, capacity);
        }
        pieces.push({ key, lines, pinned, held, choices });
    }

    let budget = catalog.budget;
    const prices = [];
    for (const { id } of skills) {
        const pin = pinOf(build, id), base = fixed.get(id) ?? 0;
        const arcana = arcanaOf.get(id), gear = optional.get(id);
        const wanted = has(pin.target) || id === free;
        if (has(pin.arcana) && id !== mode.arcana) row(arcana, ones(arcana), pin.arcana, pin.arcana);
        if (has(pin.gear)) {
            if (pin.gear < base || pin.gear > base + gear.length) return null;
            if (gear.length > 0) row(gear, ones(gear), pin.gear - base, pin.gear - base);
        }
        if (base > 10) return null;
        const ranks = has(pin.ranks) ? [pin.ranks, pin.ranks] : [0, wanted ? 9 : 0];
        const board = has(pin.board) ? [pin.board, pin.board] : [0, wanted ? 4 : 0];
        const outside = [...arcana, ...gear];
        if (gear.length > 1) row(gear, ones(gear), 0, gear.length, true);
        if (wanted) row(outside, ones(outside), 0, 12 + gear.length, true);
        if (wanted) for (const part of [0, 1]) {
            const both = arcana.filter((_, i) => i % 2 === part);
            row(both, ones(both), 0, 9, true);
        }
        if (id === mode.total) {
            const rank = variable(ranks[1] - ranks[0], true, -1), price = variable(cost(9), false);
            for (const v of outside) model.cost[v] = -1;
            for (const [slope, less] of [[1, 0], [2, 3], [4, 15]]) row([price, rank], [1, -slope], slope * ranks[0] - less, 99);
            prices.push(price);
            continue;
        }
        if (id === mode.arcana) for (const v of arcana) model.cost[v] = -1;
        if (!has(pin.target)) {
            if (id !== mode.arcana) { budget -= cost(ranks[0]); continue; }
            budget -= cost(ranks[0]);
            continue;
        }
        // Levels from cards and gear leave the rest to ranks and boards; boards cost no skill points.
        const need = pin.target - 1 - base;
        row(outside, ones(outside), Math.max(0, need - ranks[1] - board[1]), need - ranks[0] - board[0]);
        if (need - ranks[0] - board[0] < 0) return null;
        const most = need - board[1];
        if (has(pin.ranks)) { budget -= cost(pin.ranks); continue; }
        if (most <= 0) continue;
        const price = variable(cost(9), false);
        for (const [slope, less] of [[1, 0], [2, 3], [4, 15]])
            if (slope * most - less > 0) row([price, ...outside], [1, ...outside.map(() => slope)], slope * most - less, 999);
        prices.push(price);
    }
    if (budget < 0) return null;
    if (prices.length * cost(9) > budget) row(prices, ones(prices), 0, budget);

    const result = minimize(model, options);
    if (!result) return null;
    const x = result.x, sum = list => list.reduce((total, v) => total + x[v], 0);
    if (mode.arcana) return sum(arcanaOf.get(mode.arcana));
    if (mode.total) {
        const pin = pinOf(build, mode.total);
        return 1 + (fixed.get(mode.total) ?? 0) + (pin.ranks ?? 0) + (pin.board ?? 4) - result.objective;
    }

    const levels = {};
    let left = catalog.budget;
    for (const { id } of skills) {
        const pin = pinOf(build, id), arcana = sum(arcanaOf.get(id)), gear = (fixed.get(id) ?? 0) + sum(optional.get(id));
        let ranks = pin.ranks ?? 0, board = pin.board ?? 0;
        if (has(pin.target)) {
            const rest = pin.target - 1 - arcana - gear;
            ranks = pin.ranks ?? Math.max(0, rest - (pin.board ?? 4));
            board = rest - ranks;
        }
        left -= cost(ranks);
        levels[id] = { ranks, board, arcana, gear };
    }
    // The split between ranks and boards is open. Spend spare skill points first, the cheapest rank first, to save board points.
    for (let price = 1; price <= 4; price++)
        for (let again = true; again;) {
            again = false;
            for (const { id } of skills) {
                const pin = pinOf(build, id), level = levels[id];
                if (!has(pin.target) || has(pin.board) || has(pin.ranks) || level.board === 0 || level.ranks === 9) continue;
                if (cost(level.ranks + 1) - cost(level.ranks) !== price || price > left) continue;
                level.ranks++; level.board--; left -= price;
                again = true;
            }
        }
    const gear = {};
    for (const piece of pieces) {
        const used = [...piece.choices].filter(([, v]) => x[v] === 1).map(([id]) => id);
        const lines = piece.lines.map((line, i) => {
            const at = piece.held[i] ? used.indexOf(piece.held[i]) : -1;
            return at >= 0 ? used.splice(at, 1)[0] : piece.pinned[i];
        });
        piece.lines.forEach((line, i) => { if (line === '' && lines[i] === 0 && used.length > 0) lines[i] = used.shift(); });
        gear[piece.key] = lines;
    }
    const cards = Array.from({ length: CARDS }, (_, card) => slots.filter(s => s.card === card && x[s.on] === 1)
        .map(s => ({ id: s.id, level: 1 + x[s.more] })));
    return { levels, gear, cards };
}

export const totalOf = level => 1 + level.ranks + level.board + level.arcana + level.gear;
export const costOf = level => cost(level.ranks);

/** Only a change that is proven to work with all other inputs is suggested. */
export function suggest(catalog, job, before, next, options = {}) {
    const same = (a, b) => JSON.stringify(a) === JSON.stringify(b);
    const change = (id, pin) => ({ ...next, skills: { ...next.skills, [id]: pin } });
    const entries = Object.entries(next.skills).map(([id, pin]) => [+id, pin]);
    entries.sort((a, b) => same(pinOf(before, a[0]), a[1]) - same(pinOf(before, b[0]), b[1]));
    for (const [id, pin] of entries) {
        if (has(pin.target)) {
            const { target, ...open } = pin;
            const best = solveSkills(catalog, job, change(id, open), { total: id }, options);
            if (best !== null && best < target) return { id, label: 'Ziellevel', value: best, build: change(id, { ...pin, target: best }) };
        }
        for (const [field, label] of [['ranks', 'Ränge'], ['board', 'Board'], ['arcana', 'Arcana'], ['gear', 'Gear']]) {
            if (!has(pin[field])) continue;
            const { [field]: _, ...open } = pin;
            if (solveSkills(catalog, job, change(id, open), {}, options)) return { id, label, value: -1, build: change(id, open) };
        }
    }
    return null;
}
