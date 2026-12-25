// The plan of one class and everything calculated from it. No page access; views read this object and listen to "changed".
import { hold, release } from './gear.js';
import { createMap, groupOf, countOf, better, pointLimit, manualRoute, withNode, SEEDS, QUICK_ROUNDS } from './boards.js';
import { Aborted } from './pool.js';
import { GROUPS, emptyPlan } from './share.js';
import { withLevel } from './stigma.js';

const has = value => value !== undefined && value !== null;

export class Planner {
    constructor(catalog, pool, changed, save) {
        Object.assign(this, { catalog, pool, changed, save, section: 'skill-planner' });
    }

    get skills() { return this.owner.skills; }
    get build() { return this.plan.build; }
    get editing() { return this.pending ?? this.plan.build; }
    get checking() { return !!this.pending; }
    get hasTargets() { return Object.values(this.build.skills).some(pin => has(pin.target)); }
    pin(id) { return this.editing.skills[id] ?? {}; }

    open(job, plan = emptyPlan()) {
        this.work?.abort();
        for (const group of Object.values(this.groups ?? {})) group.work?.abort();
        this.owner = this.catalog.classes.find(c => c.id === job);
        Object.assign(this, { job, plan, pending: null, solution: null, allowed: null, problem: null, suggestion: null, totals: {}, arcana: {}, minimum: null });
        this.groups = {};
        this.followBoards();
        return this.submit(plan.build, true);
    }

    /** Wishes for Arcana: entered ones and those the plan needs for a target. */
    get goals() {
        const goals = {};
        for (const [id, pin] of Object.entries(this.build.skills)) {
            if (has(pin.arcana)) goals[id] = pin.arcana;
            else if (has(pin.target) && this.solution?.levels[id].arcana > 0) goals[id] = this.solution.levels[id].arcana;
        }
        return goals;
    }
    arcanaMaximum(id) { return this.hasTargets ? this.arcana[id] ?? null : this.allowed?.[id].at(-1) ?? null; }

    soulbinds(pieces) {
        let used = 0, capacity = 0;
        for (const piece of pieces) {
            const gear = this.build.gear[piece];
            if (!gear) continue;
            capacity += [...gear.lines, gear.philosopher ?? '-'].filter(line => line === '' || /^\d+$/.test(line)).length;
            used += this.solution?.gear[piece]?.filter(id => id > 0).length ?? 0;
        }
        return { used, capacity };
    }
    get hasAutomaticSlots() { return Object.values(this.editing.gear).some(g => g.lines.includes('') || g.philosopher === ''); }

    edit(id, field, value) {
        const pin = { ...this.pin(id) };
        let next = this.editing;
        // Removing one target by hand also frees the slots that were only kept for it.
        if (field === 'target' && has(pin.target) && !has(value)) next = release(next, id);
        if (has(value)) pin[field] = value; else delete pin[field];
        const skills = { ...next.skills, [id]: pin };
        if (Object.keys(pin).length === 0) delete skills[id];
        return this.submit({ ...next, skills });
    }
    clearArcana() {
        const skills = {};
        for (const [id, { arcana, ...pin }] of Object.entries(this.editing.skills)) if (Object.keys(pin).length > 0) skills[id] = pin;
        const next = { ...this.editing, skills };
        return this.submit(this.solution ? hold(next, this.solution.gear) : next);
    }
    selectSet(card, id) { this.plan.sets[card] = id; this.save(); this.changed(); }
    /** Target levels of Stigma skills; nothing is calculated with them. Without an id all are removed. */
    setStigma(id, level) {
        this.plan.stigma = id === undefined ? {} : withLevel(this.catalog, this.plan.stigma, id, level);
        this.save();
        this.changed();
    }
    show(section) {
        this.section = section;
        this.maxima();
        this.followBoards();
        this.changed();
    }

    submit(next, restoring = false) { return this.running = this.check(next, restoring); }
    /** Waits until no change is being checked, so that the plan holds the last accepted one. */
    async settled() { while (this.pending) await this.running; }
    /** A rejected change leaves the plan as it was; what its check stopped or held back goes on. */
    resume() {
        this.totals = { ...this.totals };
        this.arcana = { ...this.arcana };
        this.followBoards();
        this.maxima();
    }

    async check(next, restoring) {
        this.work?.abort();
        const work = this.work = new AbortController();
        this.pending = next;
        this.suggestion = this.problem = null;
        this.changed();
        let answer;
        try {
            answer = await this.pool.run('solve', { job: this.job, build: next, before: restoring ? null : this.build }, { signal: work.signal, priority: 0 });
        } catch (error) {
            if (error instanceof Aborted) return false;
            this.pending = null;
            this.problem = 'Berechnung unvollständig. Bitte erneut versuchen.';
            this.resume();
            this.changed();
            return false;
        }
        this.pending = null;
        if (!answer.solution) {
            this.problem = restoring ? 'Gespeicherter Plan ist ungültig. Bitte Eingaben prüfen.'
                : 'Änderung nicht möglich. Ziel anpassen, eine Fixierung lösen oder einen passenden Gear-Slot freigeben.';
            this.suggestion = answer.suggestion;
            // A broken plan is shown as empty, but the stored one is only replaced by the next accepted change.
            if (restoring) { this.plan = { ...this.plan, build: { skills: {}, gear: {} } }; const problem = this.problem; await this.submit(this.plan.build, 'empty'); this.problem = problem; }
            this.changed();
            if (!restoring) this.resume();
            return false;
        }
        this.plan = { ...this.plan, build: next };
        this.solution = answer.solution;
        this.allowed = answer.allowed;
        this.totals = {};
        this.arcana = {};
        if (!restoring) this.save();
        this.changed();
        this.followBoards();
        this.maxima();
        return true;
    }

    /** Highest levels for the visible section, one by one in the background. */
    async maxima() {
        const kind = this.section === 'skill-planner' ? 'total' : this.section === 'arcana' && this.hasTargets ? 'arcana' : null;
        if (!kind || !this.solution || this.checking) return;
        const store = kind === 'total' ? this.totals : this.arcana, { signal } = this.work;
        const { job, build } = this;
        if (store.started) return;
        Object.defineProperty(store, 'started', { value: true });
        await Promise.all(this.skills.filter(({ id }) => !has(store[id])).map(async ({ id }) => {
            try {
                store[id] = await this.pool.run('maximum', { job, build, mode: { [kind]: id } }, { signal, priority: 1 });
                this.changed();
            } catch (error) {
                if (error instanceof Aborted) return;
                this.problem = 'Berechnung unvollständig. Bitte erneut versuchen.';
                this.changed();
            }
        }));
    }

    // ---- Daevanion boards ----
    get boardPlan() { return this.plan.boards; }
    limit(group) { return pointLimit(this.catalog, group); }
    needed(group, skill) { return group === 'normal' ? this.demands()[skill]?.level ?? 0 : 0; }
    demands() {
        const demands = {};
        for (const [id, pin] of Object.entries(this.build.skills))
            if (has(pin.target) || has(pin.board)) demands[id] = { level: this.solution?.levels[id].board ?? pin.board ?? 0, exact: has(pin.board) };
        return demands;
    }
    target(group, key) { return this.boardPlan.stats[group]?.[key] ?? null; }
    setNodes(group, key, skill, count) {
        const stats = this.boardPlan.stats[group] ??= {}, state = this.groups[group];
        const most = Math.min(state.maxima[key]?.all ?? Infinity, this.nodesOf(group, key));
        if (!(count > 0) || skill && count <= this.needed(group, skill) || most <= 0) delete stats[key];
        else stats[key] = Math.min(count, most);
        this.boardsEdited();
    }
    setPoints(group, points) {
        if (Number.isInteger(points) && points >= 0) this.boardPlan.points[group] = Math.min(points, this.limit(group));
        else delete this.boardPlan.points[group];
        this.boardsEdited();
    }
    clearBoards(group) { delete this.boardPlan.stats[group]; this.boardsEdited(); }
    hasRoute(group) {
        return !!this.boardPlan.manual[group] || Object.keys(this.boardPlan.stats[group] ?? {}).length > 0
            || group === 'normal' && Object.values(this.demands()).some(d => d.level > 0);
    }
    /** The route on the board: chosen by hand, or calculated when something is wanted. */
    shownRoute(group) { return this.hasRoute(group) ? this.groups[group].route : null; }
    /** Adds or removes one node by hand. From then on the group keeps this route until it is calculated again. */
    editNode(group, id, add) {
        const state = this.groups[group];
        // Without the current route the edit would replace the whole plan with this one node.
        if (group === 'normal' && this.checking || this.hasRoute(group) && (!state.route || state.busy && !state.current)) return;
        const ids = this.shownRoute(group)?.ids ?? [], map = this.mapOf(state);
        const next = manualRoute(map, add ? withNode(map, ids, id) : ids.filter(own => own !== id)).ids;
        if (next.length === manualRoute(map, ids).ids.length) return;
        state.undo.push(this.boardPlan.manual[group]);
        this.boardPlan.manual[group] = next;
        this.boardsEdited();
    }
    undoNode(group) { this.setManual(group, this.groups[group].undo.pop()); }
    calculateAgain(group) { this.groups[group].undo = []; this.setManual(group); }
    setManual(group, ids) {
        if (ids) this.boardPlan.manual[group] = ids; else delete this.boardPlan.manual[group];
        this.boardsEdited();
    }
    mapOf(state) { return state.map ??= createMap(this.catalog, state.boards); }
    boardsEdited() { this.save(); this.followBoards(); this.changed(); }
    nodesOf(group, key, board = null) {
        return this.groups[group].boards.filter(b => board === null || b.id === board)
            .reduce((sum, b) => sum + b.nodes.filter(n => this.catalog.kinds[n[3]].key === key).length, 0);
    }

    followBoards() {
        for (const id of GROUPS) {
            if (!this.groups[id]) {
                const boards = this.owner.boards.filter(b => groupOf(b.family) === id);
                this.groups[id] = { id, boards, route: null, current: false, busy: false, failed: false, maxima: {}, routes: {}, reached: {}, skills: {}, undo: [], signature: '' };
            }
        }
        if (this.section === 'daevanion') for (const id of GROUPS) this.refresh(id);
        if (this.section === 'skill-planner') this.findMinimum();
    }

    retry(group) { this.groups[group].signature = ''; this.refresh(group); }

    async refresh(id) {
        const state = this.groups[id];
        if (state.boards.length === 0 || id === 'normal' && (this.checking || !this.solution)) { if (id === 'normal') state.current = false; return; }
        const points = this.boardPlan.points[id], key = [];
        const skills = id === 'normal' ? this.demands() : {};
        const stats = Object.fromEntries(Object.entries(this.boardPlan.stats[id] ?? {}).filter(([stat]) => this.nodesOf(id, stat) > 0));
        const manual = this.boardPlan.manual[id], signature = JSON.stringify([points, skills, Object.entries(stats).sort(), manual]);
        if (state.signature === signature) { if (!state.busy && !state.failed) state.current = true; return; }
        state.work?.abort();
        if (manual) {
            Object.assign(state, { signature, manual: true, route: manualRoute(this.mapOf(state), manual), current: true, busy: false, failed: false, maxima: {}, routes: {}, reached: {},
                skills: Object.fromEntries(Object.entries(skills).filter(([, d]) => d.level > 0).map(([skill, d]) => [skill, d.level])) });
            return;
        }
        const work = state.work = new AbortController(), { signal } = work;
        const inputs = { skills, stats, budget: points ?? this.limit(id) };
        // The route behind a shown maximum guarantees that choosing this maximum works.
        const starts = !state.route ? [] : [state.route.ids, ...Object.entries(stats)
            .filter(([stat, count]) => count > countOf(state.route, stat) && state.routes[stat]).map(([stat]) => state.routes[stat])];
        Object.assign(state, { signature, manual: false, busy: true, current: false, failed: false, maxima: {}, routes: {}, reached: {} });
        const task = { job: this.job, boards: state.boards.map(b => b.id) };
        try {
            await new Promise(done => setTimeout(done, 120));
            const show = route => { Object.assign(state, { route, current: true, skills: wanted }); this.changed(); };
            const wanted = Object.fromEntries(Object.keys(stats).filter(s => s.startsWith('skill:')).map(s => [s.slice(6), 0]));
            for (const [skill, demand] of Object.entries(skills)) if (demand.level > 0) wanted[skill] = demand.level;
            const route = await this.route({ ...task, inputs, starts }, signal, show);
            show(route);
            const kinds = state.boards.flatMap(b => b.nodes.map(n => this.catalog.kinds[n[3]]));
            const questions = [...new Set(kinds.map(k => k.key).filter(Boolean))].map(stat => ({ stat, board: null }));
            if (state.boards.length > 1)
                for (const stat of new Set(kinds.map(k => k.stat).filter(Boolean)))
                    for (const board of state.boards) if (this.nodesOf(id, stat, board.id) > 0) questions.push({ stat, board: board.id });
            const reached = Object.fromEntries(Object.entries(stats).map(([stat, count]) => [stat, Math.min(count, countOf(route, stat))]));
            const store = (stat, board, count) => { const own = state.maxima[stat] ??= {}; own[board ?? 'all'] = Math.max(own[board ?? 'all'] ?? 0, count); };
            // Missing board points for skills never open room for stats; only what lies on the way is there.
            if (route.cost > inputs.budget) for (const { stat, board } of questions) store(stat, board, countOf(route, stat, board ?? 'all'));
            else await Promise.all(questions.map(async ({ stat, board }) => {
                const best = await this.pool.run('most', { ...task, inputs: { ...inputs, stats: reached }, key: stat, board, starts: [route.ids] }, { signal, priority: board === null ? 3 : 4 });
                store(stat, board, Math.max(countOf(route, stat, board ?? 'all'), countOf(best, stat, board ?? 'all')));
                // A route found for one board can also be the best one for the whole group.
                if (countOf(best, stat) > (state.reached[stat] ?? -1)) { state.reached[stat] = countOf(best, stat); state.routes[stat] = best.ids; }
                if (state.maxima[stat].all !== undefined) store(stat, null, countOf(best, stat));
                this.changed();
            }));
            state.busy = false;
        } catch (error) {
            if (error instanceof Aborted) return;
            Object.assign(state, { busy: false, failed: true });
        }
        this.changed();
    }

    /** Several searches side by side; a short one is shown until they are done. */
    async route(task, signal, show) {
        const run = extra => this.pool.run('route', { ...task, ...extra }, { signal, priority: 2 });
        const quick = run({ seeds: [1], rounds: QUICK_ROUNDS });
        const full = Promise.all(SEEDS.map(seed => run({ seeds: [seed] })));
        full.catch(() => { });
        show(await quick);
        return better([...await full, await quick], task.inputs.budget);
    }

    /** Points of the cheapest route found for the planned skill levels alone. */
    async findMinimum() {
        if (this.checking || !this.solution) return;
        const demands = this.demands(), boards = this.groups.normal.boards.map(b => b.id), signature = JSON.stringify([this.job, boards, demands]);
        if (this.minimum?.signature === signature) return;
        this.minimum?.work?.abort();
        const minimum = this.minimum = { signature, work: new AbortController(), pending: true, points: 0 };
        if (!Object.values(demands).some(d => d.level > 0)) { minimum.pending = false; return; }
        try {
            const store = route => { minimum.points = route.skillsReached ? route.cost : null; };
            if (boards.length === 0) store({ skillsReached: false });
            // The first result may still get cheaper; it is marked until the full search is done.
            else store(await this.route({ job: this.job, boards, inputs: { skills: demands, stats: {}, budget: 9999 }, starts: [] }, minimum.work.signal,
                route => { if (route.skillsReached) { store(route); minimum.pending = false; minimum.refining = true; this.changed(); } }));
        } catch (error) {
            if (error instanceof Aborted) return;
            minimum.failed = true;
        }
        minimum.pending = minimum.refining = false;
        this.changed();
    }
}
