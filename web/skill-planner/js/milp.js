// Exact solver for small integer programs: bounded dual simplex on a dense tableau with branch and bound.
// Every variable has finite bounds, so the start is always dual feasible and no first phase is needed.
const EPS = 1e-7, PIVOT = 1e-7, INTEGER = 1e-6;

export class SolverLimit extends Error {}

/**
 * Minimizes cost·x. The costs of all solutions must be whole numbers.
 * Rows marked "whole" have whole activities; branching on such sums first avoids trying interchangeable parts one by one.
 * @param {{lo:number[],hi:number[],cost:number[],integer:boolean[],rows:{index:number[],value:number[],lo:number,hi:number,whole?:boolean}[]}} model
 * @returns {{x:number[],objective:number}|null} null when proven infeasible
 */
export function minimize(model, { timeLimit = 5000 } = {}) {
    const until = performance.now() + timeLimit;
    // A search order that is unlucky for one model is quick for another, so a long search starts again with the next one.
    for (let effort = 2000; ; effort *= 2)
        for (const [up, sums, start] of [[true, true, 7], [true, false, 7], [false, true, 7], [true, true, 1234567]]) {
            const result = search(model, up, sums, start, effort, until);
            if (result !== undefined) return result;
        }
}

/** Undefined when the effort is used up. */
function search(model, upFirst, sumsFirst, seed, effort, until) {
    const n = model.lo.length, m = model.rows.length;
    // Slack n+i is the activity of row i.
    const lo = Float64Array.from([...model.lo, ...model.rows.map(r => r.lo)]);
    const hi = Float64Array.from([...model.hi, ...model.rows.map(r => r.hi)]);
    for (let v = 0; v < n + m; v++) if (lo[v] > hi[v]) return null;

    // Tiny positive extra costs break ties. Together they stay below half a unit, so the optimum does not change.
    const SHARE = .4, active = Math.max(1, n);
    const perturbed = new Float64Array(n);
    let offset = 0;
    for (let j = 0; j < n; j++) {
        seed = (seed * 48271) % 2147483647;
        const extra = hi[j] > lo[j] ? SHARE / active / (hi[j] - lo[j]) * (.5 + .5 * seed / 2147483647) : 0;
        perturbed[j] = model.cost[j] + extra;
        offset -= extra * lo[j];
    }

    const T = new Float64Array(m * n), d = new Float64Array(n);
    const basic = new Int32Array(m), nonbasic = new Int32Array(n), where = new Int32Array(n + m);
    const xB = new Float64Array(m), xN = new Float64Array(n);
    let objective = 0, pivots = 0;

    const place = j => { const v = nonbasic[j]; return d[j] >= 0 ? lo[v] : hi[v]; };
    function pivotMatrix(r, j) {
        const row = r * n, p = 1 / T[row + j];
        for (let k = 0; k < n; k++) T[row + k] = -T[row + k] * p;
        T[row + j] = p;
        for (let i = 0; i < m; i++) {
            if (i === r) continue;
            const at = i * n, f = T[at + j];
            if (f === 0) continue;
            T[at + j] = 0;
            for (let k = 0; k < n; k++) { const t = T[row + k]; if (t !== 0) T[at + k] += f * t; }
        }
        const f = d[j];
        d[j] = 0;
        if (f !== 0) for (let k = 0; k < n; k++) d[k] += f * T[row + k];
        const out = basic[r], into = nonbasic[j];
        basic[r] = into; nonbasic[j] = out;
        where[into] = -1 - r; where[out] = j;
    }
    function values() {
        objective = offset;
        for (let j = 0; j < n; j++) xN[j] = place(j);
        for (let i = 0; i < m; i++) {
            let sum = 0;
            const at = i * n;
            for (let k = 0; k < n; k++) sum += T[at + k] * xN[k];
            xB[i] = sum;
        }
        for (let v = 0; v < n; v++) objective += perturbed[v] * value(v);
    }
    const value = v => where[v] < 0 ? xB[-1 - where[v]] : xN[where[v]];
    // Rebuilds the tableau from the model, so that rounding errors cannot pile up.
    function rebuild() {
        const wanted = [];
        for (let i = 0; i < m; i++) if (basic[i] < n) wanted.push(basic[i]);
        reset();
        const open = new Set(wanted), keep = new Set([...Array(m).keys()]);
        for (const v of open) {
            const j = where[v];
            let r = -1, size = 1e-6;
            for (const i of keep) { const a = Math.abs(T[i * n + j]); if (a > size && !kept.has(n + i)) { size = a; r = i; } }
            if (r < 0) for (const i of keep) { const a = Math.abs(T[i * n + j]); if (a > size) { size = a; r = i; } }
            if (r < 0) continue;
            pivotMatrix(r, j);
            keep.delete(r);
        }
        values();
    }
    let kept = new Set();
    function reset() {
        kept = new Set();
        for (let i = 0; i < m; i++) if (basic[i] >= n) kept.add(basic[i]);
        T.fill(0);
        for (let i = 0; i < m; i++) {
            const row = model.rows[i];
            for (let k = 0; k < row.index.length; k++) T[i * n + row.index[k]] += row.value[k];
            basic[i] = n + i; where[n + i] = -1 - i;
        }
        for (let j = 0; j < n; j++) { nonbasic[j] = j; where[j] = j; d[j] = perturbed[j]; }
    }
    for (let i = 0; i < m; i++) basic[i] = n + i;
    reset();
    values();

    // False when infeasible or not better than the limit.
    function solve(limit) {
        while (true) {
            if (objective > limit) return false;
            if ((pivots & 31) === 31 && performance.now() > until) throw new SolverLimit('time');
            let r = -1, worst = EPS;
            for (let i = 0; i < m; i++) {
                const v = basic[i], gap = Math.max(lo[v] - xB[i], xB[i] - hi[v]);
                if (gap > worst) { worst = gap; r = i; }
            }
            if (r < 0) return true;
            const out = basic[r], up = xB[r] < lo[out], at = r * n;
            let j = -1, best = Infinity, size = 0;
            for (let k = 0; k < n; k++) {
                const a = up ? T[at + k] : -T[at + k];
                if (a < PIVOT && a > -PIVOT) continue;
                const v = nonbasic[k];
                if (lo[v] === hi[v] || (d[k] >= 0 ? a < 0 : a > 0)) continue;
                const abs = Math.abs(a), ratio = Math.abs(d[k]) / abs;
                if (ratio < best - 1e-12 || ratio <= best + 1e-12 && abs > size) { best = ratio; j = k; size = abs; }
            }
            if (j < 0) return false;
            const bound = up ? lo[out] : hi[out], step = (bound - xB[r]) / T[at + j];
            const entered = xN[j] + step;
            objective += d[j] * step;
            for (let i = 0; i < m; i++) { const a = T[i * n + j]; if (a !== 0) xB[i] += a * step; }
            pivotMatrix(r, j);
            // The leaving variable stays at the bound it violated.
            if (up ? d[j] < 0 : d[j] >= 0) d[j] = up ? 0 : -1e-15;
            xN[j] = bound; xB[r] = entered;
            if (++pivots % 400 === 0) rebuild();
        }
    }
    function bounds(v, low, high) {
        lo[v] = low; hi[v] = high;
        const j = where[v];
        if (j < 0) return;
        const next = place(j), shift = next - xN[j];
        if (shift === 0) return;
        xN[j] = next;
        objective += d[j] * shift;
        for (let i = 0; i < m; i++) { const a = T[i * n + j]; if (a !== 0) xB[i] += a * shift; }
    }

    let found = null, best = Infinity;
    const stack = [];
    while (true) {
        if (pivots > effort) return undefined;
        if (solve(best - 1 + SHARE + 1e-4)) {
            let branch = -1, distance = INTEGER;
            if (sumsFirst) for (let v = n; v < n + m; v++) {
                if (!model.rows[v - n].whole || lo[v] === hi[v]) continue;
                const x = value(v), gap = Math.abs(x - Math.round(x));
                if (gap > distance) { distance = gap; branch = v; }
            }
            if (branch < 0) for (let v = 0; v < n; v++) {
                if (!model.integer[v] || lo[v] === hi[v]) continue;
                const x = value(v), gap = Math.abs(x - Math.round(x));
                if (gap > distance) { distance = gap; branch = v; }
            }
            if (branch >= 0) {
                const x = value(branch), down = !upFirst && x - Math.floor(x) < .5;
                stack.push({ v: branch, lo: lo[branch], hi: hi[branch], split: Math.floor(x), down, second: false });
                bounds(branch, down ? lo[branch] : Math.floor(x) + 1, down ? Math.floor(x) : hi[branch]);
                continue;
            }
            const x = Array.from({ length: n }, (_, v) => model.integer[v] ? Math.round(value(v)) : value(v));
            const cost = Math.round(x.reduce((sum, xv, v) => sum + model.cost[v] * xv, 0));
            for (const row of model.rows) {
                const sum = row.index.reduce((s, v, k) => s + row.value[k] * x[v], 0);
                if (sum < row.lo - 1e-4 || sum > row.hi + 1e-4) throw new SolverLimit('accuracy');
            }
            if (cost < best) { best = cost; found = x; }
        }
        while (stack.length > 0 && stack[stack.length - 1].second) {
            const last = stack.pop();
            bounds(last.v, last.lo, last.hi);
        }
        if (stack.length === 0) return found && { x: found, objective: best };
        const last = stack[stack.length - 1];
        last.second = true;
        bounds(last.v, last.down ? last.split + 1 : last.lo, last.down ? last.hi : last.split);
    }
}
