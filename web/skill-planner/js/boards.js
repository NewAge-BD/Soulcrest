// Connected routes for wanted numbers of skill and stat nodes in one point pool: the app's DaevanionStatPlanner.
// Skill demands come first, then wanted skill nodes, then stat nodes, then the lowest cost. A seeded local search: every route is
// valid, but the lowest cost and the maxima are the best ones found, not mathematically proven.
const SKILL = 1e12, SKILL_NODE = 1e9, STAT = 1e6, EXTRA = 1e3;
const HOT = 5, COLD = .3, PLAN_ROUNDS = 5000, MOST_ROUNDS = 2000;
/** Separate searches of one route; the page runs them side by side and shows a short one first. */
export const SEEDS = [1, 2, 3], QUICK_ROUNDS = 500;

export const skillKey = id => 'skill:' + id;
export const skillOfKey = key => key.startsWith('skill:') ? +key.slice(6) : null;
export const groupOf = family => ['ariel', 'azphel', 'marchutan'].includes(family) ? family : 'normal';

/** Boards of one point pool with costs and neighbours. */
export function createMap(catalog, boards) {
    const nodes = boards.flatMap((board, at) => board.nodes.map(([id, row, column, kind]) => ({ id, row, column, board: at, kind: catalog.kinds[kind] })));
    const index = new Map(nodes.map((n, i) => [n.board * 10000 + n.row * 100 + n.column, i]));
    return {
        boards: boards.map(b => b.id), nodes, cost: Int32Array.from(nodes, n => n.kind.cost),
        next: nodes.map(n => [[-1, 0], [0, -1], [0, 1], [1, 0]].map(([r, c]) => index.get(n.board * 10000 + (n.row + r) * 100 + n.column + c)).filter(i => i !== undefined)),
        roots: nodes.flatMap((n, i) => n.kind.frame === 'start' ? [i] : []),
        maximumCost: nodes.reduce((sum, n) => sum + n.kind.cost, 0)
    };
}

const matching = (map, key, board = null) => map.nodes.flatMap((n, i) => n.kind.key === key && (board === null || map.boards[n.board] === board) ? [i] : []);
/** Most points the game gives per pool (user, 2026-12-24; 416 and 180 also match the strongest public characters). */
const LIMITS = { normal: 416, ariel: 180, azphel: 180 };
export const pointLimit = (catalog, group) => LIMITS[group] ?? catalog.marchutanPoints;
export const available = (map, key, board = null) => matching(map, key, board).length;

/**
 * inputs: { skills: { id: { level, exact } }, stats: { key: count }, budget }. starts are earlier routes to continue from.
 * Without enough points for the skills alone the budget is exceeded for them, never for a stat.
 */
export function plan(map, inputs, starts = [], seeds = SEEDS, rounds = PLAN_ROUNDS) {
    return better(seeds.map(seed => {
        const first = searchRoute(map, inputs, null, null, starts, rounds, seed);
        if (first.skillsReached) return first;
        const needed = searchRoute(map, { ...inputs, stats: {}, budget: Infinity }, null, null, starts, 2 * rounds, seed);
        return needed.cost > inputs.budget ? needed : searchRoute(map, inputs, null, null, [needed.ids], rounds, seed);
    }), inputs.budget);
}

/** The best of several routes: all skills within the budget, then all skills, then the closest one. */
export function better(routes, budget) {
    const rank = r => !r.skillsReached ? 2 : r.cost > budget ? 1 : 0, value = r => rank(r) === 1 ? r.cost : r.loss;
    return routes.reduce((best, r) => rank(r) < rank(best) || rank(r) === rank(best) && value(r) < value(best) ? r : best);
}

/** Best route for as many nodes of one key as possible, on all boards or on one, with the other inputs kept. */
export function most(map, inputs, key, board, starts = []) {
    const { [key]: _, ...stats } = inputs.stats;
    return searchRoute(map, { ...inputs, stats }, key, board, starts, MOST_ROUNDS, 1);
}

function searchRoute(map, { skills, stats, budget }, key, board, starts, rounds, seed) {
    const demands = [], gives = map.nodes.map(() => []);
    const need = (sources, level, limit, weight, pull) => {
        for (const i of sources) gives[i].push(demands.length);
        demands.push({ level, limit, weight, pull });
    };
    for (const id of Object.keys(skills).map(Number).sort((a, b) => a - b)) {
        const { level, exact } = skills[id];
        if (level > 0 || exact) need(matching(map, skillKey(id)), level,
            exact && key !== skillKey(id) ? Math.max(level, stats[skillKey(id)] ?? 0) : Infinity, SKILL, 40);
    }
    const skillDemands = demands.length;
    for (const stat of Object.keys(stats).sort()) {
        const sources = matching(map, stat), level = Math.min(stats[stat], sources.length), skill = skillOfKey(stat) !== null;
        if (level > 0) need(sources, level, Infinity, skill ? SKILL_NODE : STAT, skill ? 25 : 14);
    }
    if (key !== null) {
        const sources = matching(map, key, board);
        need(sources, sources.length, Infinity, EXTRA, 4);
    }
    const run = (seed, start, count) => improve(map, demands, gives, budget, seed, start, count);
    // Every start is judged, but each search continues from only one of the best ones.
    const first = key !== null ? starts : starts.map(s => run(1, s, 0)).sort((a, b) => a.loss - b.loss).slice(0, SEEDS.length).map(r => idsOf(map, r.on));
    const best = run(seed, first[(seed - 1) % first.length], demands.length > 0 ? rounds : 0);
    const have = demands.map(() => 0);
    map.nodes.forEach((_, i) => { if (best.on[i]) for (const d of gives[i]) have[d]++; });
    return { ...describe(map, best.on), loss: best.loss, skillsReached: have.slice(0, skillDemands).every((n, d) => n >= demands[d].level) };
}

/** Cost and node counts of the switched on nodes. */
function describe(map, on) {
    const counts = {};
    let cost = 0;
    map.nodes.forEach((node, i) => {
        if (!on[i]) return;
        cost += node.kind.cost;
        if (node.kind.key) {
            const own = counts[node.kind.key] ??= { all: 0 };
            own.all++;
            own[map.boards[node.board]] = (own[map.boards[node.board]] ?? 0) + 1;
        }
    });
    return { ids: idsOf(map, on), cost, counts };
}

/** A route chosen by hand: the starts and every given node that is still connected to one. */
export function manualRoute(map, ids) {
    const given = new Set(ids), on = new Uint8Array(map.nodes.length), stack = [...map.roots];
    for (const root of stack) on[root] = 1;
    while (stack.length > 0) for (const to of map.next[stack.pop()]) if (!on[to] && given.has(map.nodes[to].id)) { on[to] = 1; stack.push(to); }
    return describe(map, on);
}

/** The route with one more node and the cheapest way to it; of equally cheap ways the shortest. */
export function withNode(map, ids, id) {
    const given = new Set(manualRoute(map, ids).ids), price = map.nodes.map(n => given.has(n.id) ? 0 : Infinity), from = new Map();
    const open = new Set([...map.nodes.keys()].filter(i => price[i] === 0));
    while (open.size > 0) {
        let at = -1;
        for (const i of open) if (at < 0 || price[i] < price[at]) at = i;
        open.delete(at);
        if (map.nodes[at].id === id) {
            for (let i = at; i !== undefined; i = from.get(i)) given.add(map.nodes[i].id);
            break;
        }
        for (const to of map.next[at]) if (price[at] + map.cost[to] + .001 < price[to]) { price[to] = price[at] + map.cost[to] + .001; from.set(to, at); open.add(to); }
    }
    return [...given];
}

const idsOf = (map, on) => map.nodes.flatMap((n, i) => on[i] ? [n.id] : []);
export const countOf = (route, key, board = 'all') => route?.counts[key]?.[board] ?? 0;

function generator(seed) {
    let a = seed * 0x9E3779B9 >>> 0;
    return () => {
        a = a + 0x6D2B79F5 | 0;
        let t = Math.imul(a ^ a >>> 15, 1 | a);
        t = t + Math.imul(t ^ t >>> 7, 61 | t) ^ t;
        return ((t ^ t >>> 14) >>> 0) / 4294967296;
    };
}

/** Repeatedly tears a part out of the route and grows it back along the most useful paths. */
function improve(map, demands, gives, budget, seed, start, rounds) {
    const { next, cost, nodes, roots } = map, size = nodes.length;
    const random = generator(seed), pick = n => Math.floor(random() * n);
    let on = new Uint8Array(size), have = new Int32Array(demands.length), spent = 0;
    const maximum = demands.some(d => d.weight === EXTRA);
    const length = new Float64Array(size), price = new Int32Array(size), from = new Int32Array(size), gain = new Int32Array(size);
    const mark = new Int32Array(size), stack = new Int32Array(size);
    let stamp = 0;
    // Binary heap of node and length.
    let heapNode = new Int32Array(size * 8), heapKey = new Float64Array(size * 8), heapSize = 0;

    const loss = () => {
        let total = spent;
        for (let d = 0; d < demands.length; d++) if (have[d] < demands[d].level) total += demands[d].weight * (demands[d].level - have[d]);
        return total;
    };
    const energy = () => {
        let total = maximum ? spent * .5 : spent;
        for (let d = 0; d < demands.length; d++) if (have[d] < demands[d].level) total += demands[d].pull * (demands[d].level - have[d]);
        return total;
    };
    const set = (i, value) => {
        if (on[i] === value) return;
        on[i] = value;
        const sign = value ? 1 : -1;
        spent += sign * cost[i];
        for (const d of gives[i]) have[d] += sign;
    };
    const full = i => { for (const d of gives[i]) if (have[d] >= demands[d].limit) return true; return false; };
    const worth = i => { let sum = 0; for (const d of gives[i]) if (have[d] < demands[d].level) sum += demands[d].pull; return sum; };
    const spare = i => { for (const d of gives[i]) if (have[d] <= demands[d].level) return false; return true; };
    const reach = root => {
        let top = 0;
        mark[root] = stamp;
        stack[top++] = root;
        while (top > 0) for (const to of next[stack[--top]]) if (on[to] && mark[to] !== stamp) { mark[to] = stamp; stack[top++] = to; }
    };
    const keepConnected = () => {
        stamp++;
        for (const root of roots) reach(root);
        for (let i = 0; i < size; i++) if (on[i] && mark[i] !== stamp) set(i, 0);
    };
    const splits = i => {
        on[i] = 0;
        stamp++;
        for (const to of next[i]) if (on[to]) { reach(to); break; }
        let split = false;
        for (const to of next[i]) if (on[to] && mark[to] !== stamp) split = true;
        on[i] = 1;
        return split;
    };
    const push = (node, key) => {
        if (heapSize === heapNode.length) {
            const wider = new Int32Array(heapSize * 2), keys = new Float64Array(heapSize * 2);
            wider.set(heapNode); keys.set(heapKey);
            heapNode = wider; heapKey = keys;
        }
        let at = heapSize++;
        while (at > 0) {
            const up = at - 1 >> 1;
            if (heapKey[up] <= key) break;
            heapNode[at] = heapNode[up]; heapKey[at] = heapKey[up];
            at = up;
        }
        heapNode[at] = node; heapKey[at] = key;
    };
    const pop = () => {
        const node = heapNode[--heapSize], key = heapKey[heapSize];
        let at = 0;
        while (true) {
            let child = 2 * at + 1;
            if (child >= heapSize) break;
            if (child + 1 < heapSize && heapKey[child + 1] < heapKey[child]) child++;
            if (heapKey[child] >= key) break;
            heapNode[at] = heapNode[child]; heapKey[at] = heapKey[child];
            at = child;
        }
        heapNode[at] = node; heapKey[at] = key;
    };
    const tear = () => {
        let centre;
        do centre = pick(size); while (!on[centre] && pick(4) > 0);
        const { row, column, board } = nodes[centre], radius = 1 + pick(4);
        for (let i = 0; i < size; i++)
            if (on[i] && cost[i] > 0 && nodes[i].board === board && Math.abs(nodes[i].row - row) + Math.abs(nodes[i].column - column) <= radius) set(i, 0);
        // A second small gap elsewhere lets points move between boards.
        if (pick(2) === 0) { const other = pick(size); if (cost[other] > 0) set(other, 0); }
        keepConnected();
    };
    const grow = () => {
        while (true) {
            const left = budget - spent;
            if (left <= 0 || !demands.some((d, i) => have[i] < d.level)) return;
            heapSize = 0;
            for (let i = 0; i < size; i++) {
                length[i] = on[i] ? 0 : Infinity;
                price[i] = 0; gain[i] = 0; from[i] = -1;
                if (on[i]) push(i, 0);
            }
            let best = -1, bestRate = 0;
            while (heapSize > 0) {
                const at = heapNode[0], key = heapKey[0];
                pop();
                if (key !== length[at]) continue;
                if (!on[at] && gain[at] > 0) {
                    const rate = gain[at] / price[at] * (.75 + .5 * random());
                    if (rate > bestRate) { bestRate = rate; best = at; }
                }
                for (const to of next[at]) {
                    if (on[to] || full(to)) continue;
                    const total = price[at] + cost[to];
                    if (total > left) continue;
                    const value = worth(to), step = key + cost[to] * 8 - (value > 0 ? 5 : 0) + pick(3);
                    if (step >= length[to]) continue;
                    length[to] = step; price[to] = total; gain[to] = gain[at] + value; from[to] = at;
                    push(to, step);
                }
            }
            if (best < 0) return;
            const path = [];
            for (let at = best; at >= 0 && !on[at]; at = from[at]) path.push(at);
            let grown = false;
            while (path.length > 0) {
                const i = path.pop();
                // Two nodes of one exact skill can share a path; it ends before the second one.
                if (full(i)) break;
                set(i, 1);
                grown = true;
            }
            if (!grown) return;
        }
    };
    const prune = () => {
        const extra = [];
        for (let i = 0; i < size; i++) if (on[i] && cost[i] > 0 && spare(i)) extra.push(i);
        for (let i = extra.length - 1; i > 0; i--) { const j = pick(i + 1); [extra[i], extra[j]] = [extra[j], extra[i]]; }
        extra.sort((a, b) => cost[b] - cost[a]);
        for (let again = true; again;) {
            again = false;
            for (const i of extra) {
                if (!on[i] || !spare(i)) continue;
                let links = 0;
                for (const to of next[i]) if (on[to]) links++;
                if (links > 1 && splits(i)) continue;
                set(i, 0);
                again = true;
            }
        }
    };

    for (const root of roots) set(root, 1);
    if (start) {
        const ids = new Set(start);
        for (let i = 0; i < size; i++) if (ids.has(nodes[i].id) && !full(i)) set(i, 1);
    }
    keepConnected();
    prune();
    // An earlier route may be too long for new points; drop everything rather than guess what to keep.
    if (spent > budget) for (let i = 0; i < size; i++) if (cost[i] > 0) set(i, 0);
    grow();
    prune();
    const best = on.slice();
    let bestLoss = loss(), current = energy();
    const kept = { on: on.slice(), have: have.slice(), spent };
    for (let round = 0; round < rounds; round++) {
        // Nothing is missing any more; the price does not matter for a maximum.
        if (maximum && bestLoss < EXTRA) break;
        tear();
        grow();
        prune();
        const now = loss();
        if (now < bestLoss) { bestLoss = now; best.set(on); }
        const e = energy(), heat = HOT * Math.pow(COLD / HOT, round / rounds);
        // Worse routes are allowed early on, to leave dead ends.
        if (e <= current || random() < Math.exp((current - e) / heat)) {
            current = e;
            kept.on.set(on); kept.have.set(have); kept.spent = spent;
        } else {
            on.set(kept.on); have.set(kept.have); spent = kept.spent;
        }
    }
    return { on: best, loss: bestLoss };
}
