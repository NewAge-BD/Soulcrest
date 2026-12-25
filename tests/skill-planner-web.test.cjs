// The web planner's own calculations against answers of the app's solvers (tests/fixtures/skill-planner-web).
const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { pathToFileURL } = require('node:url');

const root = path.join(__dirname, '..'), web = path.join(root, 'web/skill-planner');
const json = file => JSON.parse(fs.readFileSync(path.join(root, file), 'utf8'));
const load = name => import(pathToFileURL(path.join(web, 'js', name)));
// Like the build: a list in the order of the file, which number keys would lose.
const stigma = json('data/combat/stigma-skills.json');
stigma.skills = [...fs.readFileSync(path.join(root, 'data/combat/stigma-skills.json'), 'utf8').matchAll(/"(\d{8})":\{"class"/g)].map(([, id]) => ({ id: +id, ...stigma.skills[id] }));
const catalog = { ...json('web/skill-planner/data/catalog.json'), stigma }, reference = json('tests/fixtures/skill-planner-web/reference.json');
const jobOf = id => catalog.classes.find(c => c.id === id);
const sum = values => values.reduce((a, b) => a + b, 0);

test('skill plans match the app and obey every rule', async () => {
    const { solveSkills, totalOf, costOf } = await load('skills.js');
    for (const [i, c] of reference.skills.entries()) {
        const plan = solveSkills(catalog, c.job, c.build);
        if (c.gear === null) { assert.equal(plan, null, `case ${i} must be impossible`); continue; }
        const levels = Object.values(plan.levels);
        assert.equal(sum(levels.map(l => l.gear)), c.gear, `case ${i}: soulbinds`);
        assert.equal(sum(Object.entries(plan.gear).map(([piece, ids]) => (c.build.held?.[piece] ?? []).filter(id => id > 0 && ids.includes(id)).length)), c.kept, `case ${i}: held soulbinds`);
        assert.ok(sum(levels.map(costOf)) <= catalog.budget, `case ${i}: budget`);
        assert.equal(sum(plan.cards.flat().map(l => l.level)), 54, `case ${i}: Arcana`);
        for (const [id, pin] of Object.entries(c.build.skills)) {
            if (pin.target !== undefined) assert.ok(totalOf(plan.levels[id]) >= pin.target, `case ${i}: target of ${id}`);
            for (const field of ['ranks', 'board', 'arcana', 'gear']) if (pin[field] !== undefined) assert.equal(plan.levels[id][field], pin[field], `case ${i}: ${field} of ${id}`);
        }
        for (const ids of Object.values(plan.gear)) { const used = ids.filter(id => id > 0); assert.equal(new Set(used).size, used.length, `case ${i}: one skill per piece`); }
    }
});

test('highest levels match the app', async () => {
    const { solveSkills } = await load('skills.js');
    const cases = reference.skills.filter(c => c.maxima);
    assert.ok(cases.length > 10);
    for (const c of cases) for (const { id } of jobOf(c.job).skills) {
        assert.equal(solveSkills(catalog, c.job, c.build, { total: id }), c.maxima[id]);
        assert.equal(solveSkills(catalog, c.job, c.build, { arcana: id }), c.cards[id]);
    }
});

test('allowed Arcana levels match the app', async () => {
    const { allowedLevels } = await load('arcana.js');
    for (const c of reference.arcana) assert.deepEqual(allowedLevels(catalog, c.job, c.goals), c.allowed);
});

test('board routes are connected, reach the levels and stay within one point of the proven minimum', async () => {
    const { createMap, plan, groupOf } = await load('boards.js');
    let above = 0;
    // The first nine cover every class; SKILL_PLANNER_FULL=1 checks all of them (about 30 s).
    for (const c of process.env.SKILL_PLANNER_FULL ? reference.boards : reference.boards.slice(0, 9)) {
        const map = createMap(catalog, jobOf(c.job).boards.filter(b => groupOf(b.family) === 'normal' && b.level <= c.level));
        const route = plan(map, { skills: Object.fromEntries(Object.entries(c.levels).map(([id, level]) => [id, { level }])), stats: {}, budget: 9999 });
        check(map, route);
        for (const [id, level] of Object.entries(c.levels)) assert.ok(route.counts['skill:' + id].all >= level);
        assert.ok(route.cost >= c.points && route.cost <= c.points + 1, `${route.cost} instead of ${c.points}`);
        above += route.cost - c.points;
    }
    assert.ok(above <= 3, `${above} points above the minimum in all cases together`);
});

test('board maxima respect the points and the other targets on every board group', async () => {
    const { createMap, plan, most, groupOf, countOf, available } = await load('boards.js');
    for (const group of ['ariel', 'marchutan']) {
        const map = createMap(catalog, catalog.classes[2].boards.filter(b => groupOf(b.family) === group));
        const keys = [...new Set(map.nodes.map(n => n.kind.key).filter(Boolean))], inputs = { skills: {}, stats: { [keys[0]]: 3 }, budget: 60 };
        const route = plan(map, inputs);
        check(map, route);
        assert.ok(countOf(route, keys[0]) >= 3 && route.cost <= 60);
        for (const key of keys.slice(1, 6)) {
            const best = most(map, inputs, key, null, [route.ids]);
            check(map, best);
            assert.ok(best.cost <= 60 && countOf(best, keys[0]) >= 3);
            assert.ok(countOf(best, key) >= countOf(route, key) && countOf(best, key) <= available(map, key));
        }
    }
});

function check(map, route) {
    const chosen = new Set(route.ids), index = new Map(map.nodes.map((n, i) => [n.id, i]));
    const seen = new Set(map.roots), queue = [...map.roots];
    for (let i = queue.pop(); i !== undefined; i = queue.pop())
        for (const n of map.next[i]) if (!seen.has(n) && chosen.has(map.nodes[n].id)) { seen.add(n); queue.push(n); }
    for (const id of chosen) assert.ok(seen.has(index.get(id)), `node ${id} is not connected to a start`);
    assert.equal(sum([...chosen].map(id => map.cost[index.get(id)])), route.cost);
}

test('gear targets: chances, the Philosopher slot and held soulbinds', async () => {
    const gear = await load('gear.js');
    assert.equal(gear.chance(catalog, 'weapon', '13010000', 12), 20 / 12);
    assert.ok(Math.abs(sum(Object.keys(catalog.weights.weapon).map(stat => gear.chance(catalog, 'weapon', stat, 12))) - 80) < 1e-9);
    assert.equal(gear.chance(catalog, 'weapon', 'Nothing', 12), null);
    assert.deepEqual(gear.setPhilosopher({ item: '', lines: ['Attack', ''], philosopher: '-' }, 'Attack'), { item: '', lines: ['-', ''], philosopher: 'Attack' });
    const build = { skills: {}, gear: { helm: { item: '', lines: ['', '-'] } }, held: { helm: [5, 0] } };
    assert.deepEqual(gear.bind(build, 'helm', { item: '', lines: ['Attack', ''] }).held.helm, [0, 0]);
    assert.deepEqual(gear.release(build, 5).held.helm, [0, 0]);
});

test('plan links survive the round trip and foreign content is reduced to a valid plan', async () => {
    const { cleanPlan, encodePlan, decodePlan, emptyPlan } = await load('share.js');
    const job = 'Assassin', [skill] = jobOf(job).skills;
    const plan = { build: { skills: { [skill.id]: { target: 20, board: 2 } }, gear: { weapon: { item: '', lines: ['', 'Attack', String(skill.id)], philosopher: '' } }, held: { weapon: [skill.id, 0, 0, 0] } },
        sets: { Bell: 'vigor' }, stigma: { [stigma.skills.find(s => s.class === job).id]: 7 }, boards: { stats: { normal: { ['skill:' + skill.id]: 2 } }, points: { normal: 90 }, manual: {} } };
    assert.deepEqual(await decodePlan(catalog, await encodePlan(job, plan)), { job, plan });
    assert.equal(await decodePlan(catalog, 'broken'), null);
    assert.equal(await decodePlan(catalog, await encodePlan('Nobody', plan)), null);
    for (const raw of [null, 5, [], { build: 7, sets: [], boards: 'x' }]) assert.deepEqual(cleanPlan(catalog, job, raw), emptyPlan());
    const hostile = cleanPlan(catalog, job, { build: { skills: { [skill.id]: { target: '<img>' }, 1: { target: 5 } }, gear: { weapon: { item: '<b>', lines: ['<script>', 'Attack', 'Attack'] }, nowhere: { lines: [] } } },
        sets: { Bell: 'nothing' }, cooldowns: { [skill.id]: 12.5 }, boards: { stats: { normal: { x: 3 } }, points: { marchutan: 9999, ariel: -1 }, level: 1000 } });
    // Older plans also hold cooldowns, which the page no longer has. Too many points become the most the game gives, so older plans keep working.
    assert.deepEqual(hostile, { ...emptyPlan(), boards: { stats: {}, points: { marchutan: 180 }, manual: {} }, build: { skills: {}, gear: { weapon: { item: '', lines: ['-', 'Attack', '-'] } } } });
});

test('the pool drops outdated work and survives a broken worker', async () => {
    const { Pool, Aborted } = await load('pool.js');
    const workers = [];
    const pool = new Pool(() => { const w = { sent: [], postMessage(m) { this.sent.push(m); }, terminate() { this.ended = true; } }; workers.push(w); return w; }, 1);
    const stop = new AbortController();
    const old = pool.run('a', 1, { signal: stop.signal }), late = pool.run('b', 2, { priority: 3 }), soon = pool.run('c', 3, { priority: 0 });
    stop.abort();
    await assert.rejects(old, Aborted);
    const last = pool.run('d', 4, { priority: 5 });
    assert.equal(workers[0].ended, true);
    assert.equal(workers[1].sent[0].task, 'c');
    workers[1].onmessage({ data: { id: workers[1].sent[0].id, result: 'C' } });
    assert.equal(await soon, 'C');
    workers[1].onerror({});
    await assert.rejects(late, /worker/);
    workers[2].onmessage({ data: { id: workers[2].sent[0].id, error: 'limit' } });
    await assert.rejects(last, /limit/);
});

test('every text has an English version', async () => {
    const english = { ...json('src/Soulcrest.App/Localization/en.json'), ...json('web/skill-planner/texts.en.json') };
    const missing = [];
    for (const file of fs.readdirSync(path.join(web, 'js'))) {
        const code = fs.readFileSync(path.join(web, 'js', file), 'utf8').replace(/^\s*(\/\/|\/\*\*|\*).*$/gm, '');
        for (const [, call] of code.matchAll(/\b[TF]\(((?:[^()`]|\([^()`]*\))*)\)/g))
            for (const [, text] of call.matchAll(/(?:^|\? |: )'([^']+)'/g)) if (!(text in english)) missing.push(text);
        // Messages and labels that are translated where they are shown.
        for (const [, text] of code.matchAll(/'([^'\n]*[äöüßÄÖÜ„][^'\n]*)'/g)) if (!(text in english) && !text.includes(' / Der ')) missing.push(text);
    }
    assert.deepEqual(missing, []);
});

test('markup escapes inserted values', async () => {
    const { html, flag } = await load('dom.js');
    assert.equal(html`<b title="${'"<'}" aria-pressed="${false}" ${flag('disabled', true)}>${['<i>', html`<u></u>`, null, false]}</b>`.text,
        '<b title="&quot;&lt;" aria-pressed="false" disabled>&lt;i&gt;<u></u></b>');
});

test('the Top 100 preset gives every class a valid plan with automatic slots', async () => {
    const usage = json('web/skill-planner/data/top-players.json');
    const [{ bind, itemsByUse, preset }, { cleanPlan }, { linesOf, solveSkills }] = await Promise.all(['gear.js', 'share.js', 'skills.js'].map(load));
    const pieces = [...catalog.active, ...catalog.passive];
    for (const { id: job } of catalog.classes) {
        let build = { skills: {}, gear: {} };
        for (const piece of pieces) {
            const { worn, others } = itemsByUse(catalog, usage, job, piece);
            assert.ok(worn.every((item, i) => i === 0 || worn[i - 1].share >= item.share), `${job} ${piece}: order`);
            assert.ok(others.every(item => !worn.some(w => w.name === item.name)));
            build = bind(build, piece, preset(catalog, usage, job, piece, build.gear[piece]));
            assert.equal(build.gear[piece].item, worn[0].name);
        }
        assert.ok(Object.values(build.gear).every(g => g.item), `${job}: every piece has an item`);
        const lines = Object.values(build.gear).flatMap(linesOf);
        assert.ok(lines.filter(line => line === '').length >= 10, `${job}: automatic slots`);
        assert.ok(lines.some(line => line && line !== '-'), `${job}: attributes`);
        const plan = { ...JSON.parse(JSON.stringify(cleanPlan(catalog, job, {}))), build };
        assert.deepEqual(cleanPlan(catalog, job, plan).build.gear, build.gear, `${job}: survives saving`);
        assert.ok(solveSkills(catalog, job, build), `${job}: solvable`);
    }
});

test('skill descriptions show the game text, its specializations and no invented values', async () => {
    const infos = json('web/skill-planner/data/skill-info.json');
    const [{ skillInfo }, { setLanguage, useTexts }] = await Promise.all(['view-info.js', 'i18n.js'].map(load));
    useTexts(json('web/skill-planner/texts.en.json'));
    const text = (skill, level) => skillInfo(skill, infos[skill.id], level).text;
    for (const { id: job, skills } of catalog.classes) for (const skill of skills) {
        const info = infos[skill.id];
        assert.ok(info.text, `${job} ${skill.id}: text`);
        if (skill.active && info.text) assert.deepEqual(info.specialties.map(s => s[0]), [8, 8, 8, 12, 16]);
        for (const language of ['de', 'en']) {
            setLanguage(language);
            assert.doesNotMatch(text(skill, 12), /undefined|NaN|\{|null|\[object|https?:/, `${job} ${skill.id} ${language}`);
        }
    }
    setLanguage('en');
    const skill = id => catalog.classes.flatMap(c => c.skills).find(s => s.id === id);
    assert.match(text(skill(17040000), 12), /<span>Magic<\/span><span>Attack<\/span><span>Wind<\/span>/);
    assert.match(text(skill(17040000), 12), /<li class="open">[^]*20% MP consumed/);
    assert.match(text(skill(11790000), 1), /Status Effect Resist by <b>17<\/b>%/);
    assert.match(text(skill(11790000), 1), /Damage Tolerance Increase Cooldown: <b>1min<\/b>/);
    // The user's in-game tooltips: Survival Willpower on level 4 and Judgment Thunder, whose damage range depends on the character's Attack.
    assert.match(text(skill(17790000), 4), /Resist by <b>23<\/b>%[^]*Tolerance by <b>18<\/b>%[^]*Tolerance by <b>9<\/b>% for <b>5s<\/b>/);
    assert.match(text(skill(17040000), 10), /deals <b>828 \(\+131\.67% Attack\)<\/b> Wind damage[^]*<b>2<\/b> Stagger[^]*10% chance to inflict Root for 2s/);
    assert.match(text(skill(17240000), 2), /Cooldown<\/dt><dd>59s/);
    const { values } = infos[17090000];
    assert.ok(Object.values(infos).flatMap(i => i.values).every(v => !Array.isArray(v) || v.length === 40 && !v.includes(null)), 'every level has a value');
    assert.equal(values[0][0], '616~739');
});

test('a route edited by hand stays connected and survives links', async () => {
    const [{ createMap, manualRoute, withNode, groupOf }, { cleanPlan, encodePlan, decodePlan, emptyPlan }] = await Promise.all(['boards.js', 'share.js'].map(load));
    const boards = catalog.classes[2].boards.filter(b => groupOf(b.family) === 'normal'), map = createMap(catalog, boards);
    const empty = manualRoute(map, []), at = new Map(map.nodes.map((n, i) => [n.id, i]));
    assert.equal(empty.cost, 0);
    const far = map.nodes.at(-1).id, route = manualRoute(map, withNode(map, empty.ids, far));
    assert.ok(route.ids.includes(far) && route.cost > 0);
    // Every node of the way is needed: without any of them the far one is cut off.
    for (const id of route.ids.filter(id => map.cost[at.get(id)] > 0)) assert.ok(!manualRoute(map, route.ids.filter(own => own !== id)).ids.includes(far));
    assert.deepEqual(manualRoute(map, withNode(map, route.ids, far)).ids, route.ids);
    const plan = { ...emptyPlan(), boards: { stats: {}, points: {}, manual: { normal: route.ids } } };
    assert.deepEqual((await decodePlan(catalog, await encodePlan('Cleric', plan)))?.plan, cleanPlan(catalog, 'Cleric', plan));
    assert.deepEqual(cleanPlan(catalog, 'Cleric', plan).boards.manual.normal, route.ids);
    assert.deepEqual(cleanPlan(catalog, 'Cleric', { boards: { manual: { normal: [far, 'x', 5] } } }).boards.manual.normal, empty.ids);
});

/** A planner whose calculations wait until the test answers them. */
async function heldPlanner(section) {
    const [{ Planner }, { Aborted }, { solveSkills }, { cleanPlan }] = await Promise.all(['planner.js', 'pool.js', 'skills.js', 'share.js'].map(load));
    const jobs = [], pool = { run: (task, input, { signal } = {}) => new Promise((resolve, reject) => {
        jobs.push({ task, input, signal, resolve, reject });
        signal?.addEventListener('abort', () => reject(new Aborted()));
    }) };
    const planner = new Planner(catalog, pool, () => { }, () => { });
    planner.section = section;
    const job = 'Cleric', [skill] = jobOf(job).skills, turn = () => new Promise(done => setTimeout(done, 5));
    const open = task => jobs.filter(j => j.task === task && !j.signal.aborted && !j.done);
    const answer = async (j, value) => { j.done = true; j.resolve(value); await turn(); };
    planner.open(job, cleanPlan(catalog, job, { build: { skills: { [skill.id]: { board: 2 } } } }));
    await answer(open('solve')[0], { solution: solveSkills(catalog, job, planner.editing), allowed: {} });
    return { planner, skill, jobs, open, answer, turn };
}

test('a rejected change lets the maxima and the board minimum go on', async () => {
    const { planner, skill, open, answer } = await heldPlanner('skill-planner');
    const first = open('maximum'), [done] = first;
    await answer(done, 17);
    planner.edit(skill.id, 'target', 40);
    planner.show('gear');
    planner.minimum = null;
    planner.show('skill-planner');
    assert.equal(planner.minimum, null);
    await answer(open('solve')[0], { solution: null, suggestion: null });
    assert.equal(planner.totals[done.input.mode.total], 17);
    assert.equal(open('maximum').length, first.length - 1, 'only the missing ones are asked again');
    assert.ok(planner.minimum?.pending && open('route').length > 0);
    planner.work.abort(); planner.minimum.work.abort();
});

test('boards follow after a rejected change, wait with edits and keep the best route of a maximum', async () => {
    const { planner, skill, open, answer, turn } = await heldPlanner('gear');
    planner.edit(skill.id, 'target', 40);
    planner.show('daevanion');
    await answer(open('solve')[0], { solution: null, suggestion: null });
    const state = planner.groups.normal;
    assert.ok(state.busy);
    const node = state.boards[0].nodes.at(-1)[0];
    planner.editNode('normal', node, true);
    assert.equal(planner.boardPlan.manual.normal, undefined);
    await new Promise(done => setTimeout(done, 150));
    const route = { ids: [], cost: 0, loss: 0, counts: {}, skillsReached: true };
    for (const j of open('route')) await answer(j, route);
    const questions = open('most'), key = questions.find(q => q.input.board !== null).input.key, mine = questions.filter(q => q.input.key === key);
    const whole = mine.find(q => q.input.board === null), part = mine.find(q => q.input.board !== null);
    await answer(whole, { ids: [1, 2], counts: { [key]: { all: 20 } } });
    await answer(part, { ids: [3], counts: { [key]: { all: 14 } } });
    assert.deepEqual([state.maxima[key].all, state.routes[key]], [20, [1, 2]]);
    planner.editNode('normal', node, true);
    assert.ok(planner.boardPlan.manual.normal.includes(node));
    for (const group of Object.values(planner.groups)) group.work?.abort();
    await turn();
});

test('saving and sharing wait for a change that is still being checked', async () => {
    const { planner, skill, open, answer, turn } = await heldPlanner('gear');
    const { solveSkills } = await load('skills.js');
    planner.edit(skill.id, 'target', 5);
    let settled = false;
    const wait = planner.settled().then(() => { settled = true; });
    planner.edit(skill.id, 'target', 6);
    await turn();
    assert.equal(settled, false);
    await answer(open('solve')[0], { solution: solveSkills(catalog, 'Cleric', planner.editing), allowed: {} });
    await wait;
    assert.equal(planner.plan.build.skills[skill.id].target, 6);
});

test('the legend of a board counts the chosen and all nodes of every kind', async () => {
    const [{ boardsView }, { manualRoute }] = await Promise.all(['view-boards.js', 'boards.js'].map(load));
    const { planner } = await heldPlanner('gear');
    const board = planner.groups.normal.boards[0], kindOf = n => catalog.kinds[n[3]], nodes = board.nodes.filter(n => kindOf(n).key);
    const rows = () => new Map([...boardsView(planner, board.family).text.matchAll(/data-legend="([^"]+)".*?<b>([^<]+)<small> \/ (\d+)<\/small>/gs)].map(m => [m[1].replaceAll('&#39;', "'"), [m[2], +m[3]]]));
    const kinds = new Set(nodes.map(n => kindOf(n).key)), all = key => nodes.filter(n => kindOf(n).key === key).length;
    assert.deepEqual(new Set(rows().keys()), kinds);
    for (const [key, row] of rows()) assert.deepEqual(row, ['—', all(key)]);
    planner.boardPlan.manual = {}; planner.plan.build = { skills: {}, gear: {} };
    for (const [key, row] of rows()) assert.deepEqual(row, ['0', all(key)]);
    planner.boardPlan.manual.normal = [];
    planner.groups.normal.route = manualRoute(planner.mapOf(planner.groups.normal), []);
    planner.editNode('normal', board.nodes.at(-1)[0], true);
    const { ids } = planner.shownRoute('normal');
    assert.ok(ids.length > 1);
    for (const [key, row] of rows()) assert.deepEqual(row, [String(nodes.filter(n => ids.includes(n[0]) && kindOf(n).key === key).length), all(key)]);
    for (const group of Object.values(planner.groups)) group.work?.abort();
});

test('Stigma levels cost shards up to the limit of the app and stay outside every calculation', async () => {
    const { stigmaOf, shardsOf, scoreOf, spentShards, affordable, withLevel, MAXIMUM_SHARDS } = await load('stigma.js');
    const { cleanPlan, emptyPlan } = await load('share.js');
    assert.equal(MAXIMUM_SHARDS, +/MaximumShards = (\d+)/.exec(fs.readFileSync(path.join(root, 'src/Soulcrest.Core/Combat/StigmaCatalog.cs'), 'utf8'))[1]);
    assert.deepEqual([0, 5, 10, 15, 20].map(level => shardsOf(catalog, level)), [0, 5, 15, 35, 75]);
    // The own ladder the app is checked against.
    const steps = /int\[\] steps = (\[[^\]]+\])/.exec(fs.readFileSync(path.join(root, 'tests/Soulcrest.App.Tests/StigmaSkillTests.cs'), 'utf8'))[1];
    assert.deepEqual(Array.from({ length: 20 }, (_, i) => scoreOf(catalog, i + 1) - scoreOf(catalog, i)), JSON.parse(steps));
    for (const { id: job } of catalog.classes) {
        const skills = stigmaOf(catalog, job);
        assert.equal(skills.length, 13, job);
        let levels = {};
        for (const { id } of skills) levels = withLevel(catalog, levels, id, 99);
        // Five skills on 20 cost 375, the other 15 shards bring one more to level 10.
        assert.deepEqual([Object.values(levels).sort((a, b) => a - b), spentShards(catalog, levels)], [[10, 20, 20, 20, 20, 20], 390]);
        assert.equal(affordable(catalog, levels, skills.at(-1).id), 0);
        assert.deepEqual(cleanPlan(catalog, job, { stigma: levels }).stigma, levels);
    }
    const [{ id }, other] = stigmaOf(catalog, 'Cleric'), foreign = stigmaOf(catalog, 'Ranger')[0];
    assert.deepEqual(withLevel(catalog, { [id]: 3, [other.id]: 2 }, id, 0), { [other.id]: 2 });
    for (const value of [-1, 0, 21, 2.5, '5', '<b>', null]) assert.deepEqual(cleanPlan(catalog, 'Cleric', { stigma: { [id]: value, [foreign.id]: 5 } }), emptyPlan());
    const { planner, jobs } = await heldPlanner('skill-planner'), before = jobs.length;
    planner.setStigma(id, 12);
    assert.deepEqual([planner.plan.stigma, jobs.length], [{ [id]: 12 }, before]);
    planner.setStigma();
    assert.deepEqual(planner.plan.stigma, {});
    planner.work.abort(); planner.minimum?.work?.abort();
});

test('Stigma cards and descriptions show the game text without invented values', async () => {
    const [{ stigmaView }, { stigmaOf }, { skillInfo }, { setLanguage, useTexts, missing }] = await Promise.all(['view-stigma.js', 'stigma.js', 'view-info.js', 'i18n.js'].map(load));
    useTexts({ ...json('src/Soulcrest.App/Localization/en.json'), ...json('web/skill-planner/texts.en.json') });
    missing.clear();
    for (const language of ['de', 'en']) for (const { id: job } of catalog.classes) {
        setLanguage(language);
        const skills = stigmaOf(catalog, job), view = levels => stigmaView({ catalog, job, plan: { stigma: levels } }).text;
        for (const levels of [{}, { [skills[0].id]: 20, [skills[1].id]: 5 }]) {
            const text = view(levels);
            assert.equal(text.match(/data-stigma-skill=/g).length, 13);
            assert.doesNotMatch(text, /undefined|NaN|\{|null|\[object/, `${job} ${language}`);
        }
        assert.match(view({ [skills[0].id]: 20, [skills[1].id]: 5 }), /data-stigma-shards="80"/);
        assert.match(view({ [skills[0].id]: 20 }), language === 'de' ? /data-stigma-score="12500".*?\+12\.500/s : /data-stigma-score="12500".*?\+12,500/s);
        for (const skill of skills) for (const level of [0, 1, 20]) assert.doesNotMatch(skillInfo(skill, skill, level, true).text, /undefined|NaN|\{|null|\[object|\?</, `${skill.id} ${language} ${level}`);
    }
    assert.match(skillInfo(stigmaOf(catalog, 'Gladiator')[0], stigmaOf(catalog, 'Gladiator')[0], 5, true).text, /Each one becomes active automatically[^]*Cooldown<\/dt><dd>1min/);
    assert.deepEqual([...missing], []);
});

// The app has the same preset (TopGearCatalogTests). After new data: SKILL_PLANNER_WRITE=1 node --test tests/skill-planner-web.test.cjs
test('the Top 100 preset and its item order match the answers the app is checked against', async () => {
    const file = 'tests/fixtures/skill-planner-web/top-gear.json', usage = json('web/skill-planner/data/top-players.json');
    const { itemsByUse, itemsFor, preset } = await load('gear.js');
    const worn = [], presets = [];
    for (const { id: job } of catalog.classes) for (const piece of [...catalog.active, ...catalog.passive]) {
        const used = itemsByUse(catalog, usage, job, piece).worn;
        worn.push([job, piece, used.map(i => i.name)]);
        // Without a choice, with the Philosopher slot in use, and for the items with the fewest and the most slots.
        const items = itemsFor(catalog, job, piece).toSorted((a, b) => a.slots - b.slots);
        for (const gear of [{ item: '', lines: [] }, { item: '', lines: ['Attack'], philosopher: '' }, { item: items[0].name, lines: [] }, { item: items.at(-1).name, lines: ['-'], philosopher: '-' }]) {
            const result = preset(catalog, usage, job, piece, gear);
            presets.push([job, piece, gear.item, gear.philosopher ?? null, result.item, result.lines, result.philosopher ?? null]);
        }
    }
    const answers = { worn, presets };
    if (process.env.SKILL_PLANNER_WRITE) fs.writeFileSync(path.join(root, file), '{"worn":[\n' + worn.map(r => JSON.stringify(r)).join(',\n') + '\n],"presets":[\n' + presets.map(r => JSON.stringify(r)).join(',\n') + '\n]}\n');
    assert.deepEqual(answers, json(file));
});
