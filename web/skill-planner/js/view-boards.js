import { T, F, L, N, html, flag, has, status, skillName, icon, getLanguage } from './view-common.js';
import { GROUPS } from './share.js';
import { countOf, groupOf, skillKey, skillOfKey } from './boards.js';
import { totalOf } from './skills.js';

const SPACING = 144, SIZE = 114, MARGIN = 26;
// The node images have a 134 px canvas whose visible part starts at 5,6 and is 126x125 px large.
const SPRITE = { x: -SIZE * 5 / 126, y: -SIZE * 6 / 125, width: SIZE * 134 / 126, height: SIZE * 134 / 125 };
const frame = (kind, lit = true) => `daevanion/ut_fwindow_daevanion_node_${kind.frame}${lit || kind.frame === 'start' ? '' : '_disabled'}_sprite.png`;
const skillIn = kind => kind.effects.find(e => has(e.skill))?.skill ?? null;

/** One node with its picture and values, drawn around 0,0. */
function node(planner, kind, lit) {
    const skill = skillIn(kind), middle = SIZE / 2, two = kind.effects.length > 1;
    const line = (value, y, size, name = '') => html`<text x="${middle}" y="${y}" font-size="${size}" class="${name}" ${value.length * size * .56 > 64 && html`textLength="66" lengthAdjust="spacingAndGlyphs"`}>${value}</text>`;
    return html`<image href="${frame(kind, lit)}" x="${SPRITE.x}" y="${SPRITE.y}" width="${SPRITE.width}" height="${SPRITE.height}"></image>
        ${skill !== null ? html`<image href="${icon(planner, skill)}" x="${middle - 36}" y="${middle - 36}" width="72" height="72" clip-path="circle(36px at 36px 36px)"></image>`
            : kind.frame !== 'start' && html`<circle cx="${middle}" cy="${middle}" r="37" class="plate"></circle>
            ${two ? kind.effects.slice(0, 2).map((e, i) => line(L(e.label) + ' ' + L(e.text), middle - 4 + i * 24, 18))
                : [line(L(kind.effects[0].label), middle - 7, 19, 'name'), line(L(kind.effects[0].text), middle + 20, 25)]}`}`;
}
const nodeIcon = (planner, kind, title) => html`<svg class="bp-node" viewBox="-6 -8 126 130" role="img"><title>${title}</title>${node(planner, kind, true)}</svg>`;

export function boardsView(planner, family) {
    const boards = planner.owner.boards, current = boards.find(b => b.family === family);
    return html`<section class="sg-boards" data-daevanion-boards>
        <nav class="web-boards" aria-label="${T('Daevanion-Boards')}"><button type="button" aria-pressed="${!current}" class="${current ? '' : 'selected'}" data-act="board" data-family="">Daevanion Board Planner</button>
            ${boards.map(b => html`<button type="button" aria-pressed="${b === current}" class="${b === current ? 'selected' : ''}" data-act="board" data-family="${b.family}">${L(b.name)}</button>`)}</nav>
        ${current ? viewer(planner, current) : groups(planner)}</section>`;
}

/** What a route chosen by hand means, with the ways back. */
const byHand = (planner, { id, undo }) => html`<div class="bp-hand"><strong>${T('Von Hand angepasst')}</strong>
    <button type="button" ${flag('disabled', undo.length === 0)} data-act="undo-node" data-group="${id}">${T('Rückgängig')}</button>
    <button type="button" data-act="calculate-again" data-group="${id}">${T('Automatisch berechnen')}</button></div>`;

function viewer(planner, board) {
    const state = planner.groups[groupOf(board.family)], { kinds } = planner.catalog;
    const shown = planner.shownRoute(state.id), route = shown && new Set(shown.ids);
    const left = Math.min(...board.nodes.map(n => n[2])), top = Math.min(...board.nodes.map(n => n[1]));
    const width = (Math.max(...board.nodes.map(n => n[2])) - left) * SPACING + SIZE + 2 * MARGIN, height = (Math.max(...board.nodes.map(n => n[1])) - top) * SPACING + SIZE + 2 * MARGIN;
    const at = new Map(board.nodes.map(n => [n[0], [MARGIN + (n[2] - left) * SPACING, MARGIN + (n[1] - top) * SPACING]]));
    const cells = new Map(board.nodes.map(n => [n[1] * 100 + n[2], n[0]])), start = n => kinds[n[3]].frame === 'start';
    const on = n => start(n) || route?.has(n[0]), middle = id => at.get(id).map(v => v + SIZE / 2);
    const lines = route ? board.nodes.filter(on).flatMap(n => [n[1] * 100 + n[2] + 1, (n[1] + 1) * 100 + n[2]].map(cell => board.nodes.find(m => m[0] === cells.get(cell))).filter(m => m && on(m)).map(m => [middle(n[0]), middle(m[0])])) : [];
    const count = route ? board.nodes.filter(n => !start(n) && route.has(n[0])).length : 0;
    const cost = route ? board.nodes.reduce((sum, n) => sum + (route.has(n[0]) ? kinds[n[3]].cost : 0), 0) : 0;
    const title = n => { const kind = kinds[n[3]]; return L(kind.title) + (start(n) ? '' : ' · ' + kind.effects.map(e => L(e.label) + ' ' + L(e.text)).join(' · ') + ' · ' + F('{0} Punkte', kind.cost)); };
    return html`<div class="bp-bar arc" data-family="${board.family}"><h3>${L(board.name)}</h3>
            ${route ? html`<small class="bp-route">${T('Geplante Route')} · ${count} Nodes · ${F('{0} Punkte', cost)}</small>`
                : !state.busy && html`<small>${T('Noch keine Route. Setze Ziele im Board Planner oder im Skill Planner.')}</small>`}
            ${state.busy && !state.current && html`<small class="web-busy" role="status"><i></i>${T('Route wird berechnet …')}</small>`}
            ${state.manual && byHand(planner, state)}</div>
        ${manualNotice(planner, state)}
        <small class="bp-how">${T('Linksklick fügt eine Node mit dem günstigsten Weg hinzu, Rechtsklick entfernt sie. Auf Touchscreens wechselt Antippen.')}</small>
        <div class="bp-fit"><div class="bp-board"><div class="bp-viewer" data-key="viewer-${board.id}" data-board-viewer="${board.id}" data-own="class" tabindex="0" role="group" data-width="${width}" data-height="${height}" aria-label="${F('{0}: ziehen zum Verschieben, Mausrad zum Zoomen', L(board.name))}">
            <div class="bp-stage" data-board-stage data-own="style" style="width:${width}px;height:${height}px"><svg class="web-board" viewBox="0 0 ${width} ${height}">
                ${lines.map(([[x1, y1], [x2, y2]]) => html`<line x1="${x1}" y1="${y1}" x2="${x2}" y2="${y2}"></line>`)}
                ${board.nodes.map(n => html`<g data-key="n${n[0]}-${getLanguage()}" data-node="${n[0]}" class="${!route || on(n) ? '' : 'off'} ${route?.has(n[0]) && !start(n) ? 'planned' : ''} ${state.route && skillIn(kinds[n[3]]) in state.skills ? 'wanted' : ''}" transform="translate(${at.get(n[0]).join(' ')})"><title>${title(n)}</title>${node(planner, kinds[n[3]], !route || on(n))}
                    ${route?.has(n[0]) && !start(n) && html`<rect x="1" y="1" width="${SIZE - 2}" height="${SIZE - 2}" rx="22"></rect>`}</g>`)}
            </svg></div>
            <div class="bp-zoom"><button type="button" data-board-zoom="in" aria-label="${T('Vergrößern')}" title="${T('Vergrößern')}">+</button><button type="button" data-board-zoom="out" aria-label="${T('Verkleinern')}" title="${T('Verkleinern')}">−</button>
                <button type="button" data-board-zoom="width">${T('Volle Breite')}</button><button type="button" data-board-zoom="whole">${T('Ganzes Board')}</button></div></div>
        ${legend(planner, state, board, shown)}</div></div>`;
}

/** Every kind of node on this board: how many the route uses and how many there are. */
function legend(planner, { id }, board, route) {
    const found = new Map();
    for (const n of board.nodes) {
        const kind = planner.catalog.kinds[n[3]];
        if (kind.key) found.set(kind.key, { kind, all: (found.get(kind.key)?.all ?? 0) + 1 });
    }
    // Same order as the planner: single stats, combinations, then skills; frequent ones first.
    const rank = key => skillOfKey(key) !== null ? 2 : key.includes('+') ? 1 : 0;
    return html`<aside class="bp-legend" data-key="legend-${board.id}" data-board-legend="${board.id}" aria-label="${T('Nodes auf diesem Board')}">
        <header><strong>${T('Nodes auf diesem Board')}</strong><small>${T('Gewählt / vorhanden')}</small></header>
        <ul>${[...found].sort(([a, x], [b, y]) => rank(a) - rank(b) || y.all - x.all || (a < b ? -1 : 1)).map(([key, { kind, all }]) => {
            const skill = skillOfKey(key), chosen = route ? countOf(route, key, board.id) : planner.hasRoute(id) ? null : 0;
            return html`<li data-key="${key}" data-legend="${key}" class="${chosen > 0 ? '' : 'none'}">${skill !== null ? html`<i style="background-image:url('${frame(kind)}')"><img alt="" src="${icon(planner, skill)}"></i><span>${skillName(planner, skill)}</span>`
                : html`${nodeIcon(planner, kind, L(kind.title))}<span>${kind.effects.map(e => statName(planner, id, e.stat)).join(' + ')}</span>`}
                <b>${chosen ?? '—'}<small> / ${all}</small></b></li>`;
        })}</ul></aside>`;
}

function groups(planner) {
    return html`<section class="arc sp bp" data-board-planner>
        <header><h2><img src="combat-icons/daevanion.png" alt=""> Daevanion Board Planner</h2></header>
        ${status(planner)}
        <small>${T('Skill-Level aus dem Skill Planner haben immer Vorrang. Danach folgen deine Skill-Nodes, dann die Stat-Nodes.')} ${T('Routen und Höchstwerte sind die besten gefundenen, nicht mathematisch bewiesen.')}</small>
        ${GROUPS.map(id => group(planner, planner.groups[id]))}</section>`;
}

function group(planner, state) {
    const { id, boards, route } = state, entered = planner.boardPlan.points[id];
    const most = planner.limit(id);
    return html`<section class="bp-group" data-key="g-${id}" data-board-group="${id}">
        <div class="bp-head"><h3>${boards.map(b => html`<button type="button" data-family="${b.family}" data-act="board" title="${T('Board anzeigen')}">${L(b.name)}</button>`)}</h3>
            <div class="bp-points"><strong data-board-cost>${route?.cost ?? '…'} <small>/ ${entered ?? most} ${T('Punkte')}</small></strong>
                    <progress value="${Math.min(route?.cost ?? 0, entered ?? Infinity)}" max="${Math.max(1, entered ?? most)}"></progress>
                    ${route && has(entered) && entered >= route.cost && html`<span>${F('{0} übrig', entered - route.cost)}</span>`}</div>
                <div class="web-points"><label for="points-${id}">${T('Deine Punkte')}</label>
                    <input type="range" min="0" max="${most}" value="${entered ?? most}" data-change="points" data-group="${id}" data-shows="points-${id}" aria-label="${T('Deine Punkte')}: ${boards.map(b => L(b.name)).join(', ')}">
                    <input id="points-${id}" type="number" min="0" max="${most}" placeholder="${most}" value="${entered}" data-change="points" data-group="${id}">
                    <button type="button" ${flag('disabled', entered === most)} data-act="points" data-points="${most}" data-group="${id}" title="${T('Höchstens mögliche Punkte')}">Max ${most}</button></div>
                ${has(entered) && html`<button type="button" data-act="points" data-group="${id}" title="${T('Eigene Eingabe entfernen')}" aria-label="${T('Eigene Eingabe entfernen')}">×</button>`}
                <button type="button" ${flag('disabled', state.manual || !planner.boardPlan.stats[id])} data-act="clear-boards" data-group="${id}">${T('Ziele zurücksetzen')}</button>
                ${state.manual && byHand(planner, state)}
        </div>
        ${notice(planner, state, entered)}
            <div class="sp-grid">${stats(planner, boards).map(([stat, nodes]) => statCard(planner, state, stat, nodes))}</div>
            ${skillCards(planner, state)}
    </section>`;
}

/** Missing skill levels and points of a route chosen by hand. */
function manualNotice(planner, { id, manual, route, skills }) {
    if (!manual) return null;
    const missing = Object.entries(skills).map(([skill, level]) => [skill, level - countOf(route, skillKey(+skill))]).filter(([, count]) => count > 0);
    const over = route.cost - (planner.boardPlan.points[id] ?? planner.limit(id));
    return html`${missing.length > 0 && html`<div class="sp-alert" role="alert">${T('Für den Skill Planner fehlen:')} ${missing.map(([skill, count]) => skillName(planner, +skill) + ' (' + count + ')').join(', ')}</div>`}
        ${over > 0 && html`<div class="sp-alert" role="alert">${F('Die Route kostet {0} Punkte mehr, als du hast.', over)}</div>`}`;
}

function notice(planner, state, entered) {
    const { id, route, failed, busy, current } = state;
    if (state.manual) return html`${manualNotice(planner, state)}<small>${T('Ziele gelten erst wieder, wenn du automatisch berechnen lässt.')}</small>`;
    if (failed) return html`<div class="sp-alert" role="alert">${T('Berechnung unvollständig. Bitte erneut versuchen.')} <button type="button" data-act="retry" data-group="${id}">${T('Neu berechnen')}</button></div>`;
    if (route && !route.skillsReached) return html`<div class="sp-alert" role="alert">${T('Diese Board-Level sind auf den Boards nicht gemeinsam erreichbar.')}</div>`;
    if (route && has(entered) && current && route.cost > entered) return html`<div class="sp-alert" role="alert">${F('Der Skill Planner braucht {0} Punkte, {1} fehlen. Für Stats bleibt nichts übrig.', route.cost, route.cost - entered)}</div>`;
    return html`${busy && html`<small class="web-busy" role="status"><i></i>${T(current ? 'Höchstwerte werden berechnet …' : 'Route wird berechnet …')}</small>`}
        ${!has(entered) && html`<small>${F('Punktestand unbekannt. Trage deine Board-Punkte ein, sonst rechnet der Planner mit dem Maximum von {0}.', planner.limit(id))}</small>`}`;
}

/** Single stats first, common ones leading; the combination nodes follow. Each with its different nodes, most frequent first. */
function stats(planner, boards) {
    const found = new Map();
    for (const [, , , index] of boards.flatMap(b => b.nodes)) {
        const kind = planner.catalog.kinds[index];
        if (!kind.stat) continue;
        const own = found.get(kind.stat) ?? found.set(kind.stat, new Map()).get(kind.stat);
        own.set(kind, (own.get(kind) ?? 0) + 1);
    }
    const size = own => [...own.values()].reduce((a, b) => a + b, 0);
    return [...found].sort(([a, x], [b, y]) => a.includes('+') - b.includes('+') || size(y) - size(x) || (a < b ? -1 : 1))
        .map(([stat, own]) => [stat, [...own].sort((a, b) => b[1] - a[1]).map(([kind]) => kind)]);
}
const statName = (planner, group, stat) => L((group === 'marchutan' ? planner.catalog.marchutanStats[stat] : planner.catalog.stats[stat]) ?? planner.catalog.marchutanStats[stat] ?? [stat, stat]);

function controls(id, group, key, name, { manual, shown, low, high, target, placeholder, off, maximum }) {
    const act = (count, label, sign, disabled, extra = '') => html`<button type="button" class="${extra}" ${flag('disabled', manual || disabled)} data-act="nodes" data-group="${group}" data-stat="${key}" data-count="${count}" title="${label}" aria-label="${name}: ${label}">${sign}</button>`;
    return html`<div class="sp-target"><label for="${id}">Nodes</label>${act(shown - 1, T('weniger'), '−', off)}
        <input id="${id}" type="number" ${flag('disabled', manual)} min="${low}" max="${high}" placeholder="${placeholder}" value="${manual ? shown : target}" data-change="nodes" data-group="${group}" data-stat="${key}">
        ${act(shown + 1, T('mehr'), '+', shown >= high)}${act(maximum, T('Höchstwert als Ziel setzen'), 'Max', !has(maximum) || maximum <= low || target === maximum, 'max')}
        ${act('', T('Ziel entfernen'), '×', !has(target))}</div>`;
}
const goal = () => html`<em class="bp-goal">${T('Zielwert')}</em>`;
const short = (state, target, count, max) => !state.manual && has(target) && target > count && state.route && !(state.busy && !has(max)) && html`<small class="bp-short" role="status">${F('Mit den Punkten sind nur {0} erreichbar.', count)}</small>`;

function statCard(planner, state, stat, kinds) {
    const { id, route, boards, maxima } = state, target = planner.target(id, stat), max = maxima[stat]?.all ?? null, count = countOf(route, stat), chosen = new Set(route?.ids);
    const name = kinds[0].effects.map(e => statName(planner, id, e.stat)).join(' + '), nodes = boards.flatMap(b => b.nodes).filter(n => chosen.has(n[0]) && planner.catalog.kinds[n[3]].stat === stat);
    const amounts = kinds[0].effects.map(({ stat: own, text }) => '+' + N(nodes.flatMap(n => planner.catalog.kinds[n[3]].effects).filter(e => e.stat === own).reduce((sum, e) => sum + +e.amount, 0), { maximumFractionDigits: 2 }) + (text[1].endsWith('%') ? ' %' : ''));
    return html`<article data-key="${id}-${stat}" class="${has(target) ? 'target' : ''}" data-board-stat="${stat}" data-quality="${kinds[0].frame}">
        <div class="sp-name"><span class="bp-nodes">${kinds.map(kind => nodeIcon(planner, kind, L(kind.title) + ' ' + kind.effects.map(e => L(e.text)).join(' / ')))}</span>
            <strong>${name}</strong><span>${state.manual ? html`<b>${count}</b>` : html`${T('Max.')} <b>${max ?? '…'}</b>`} / ${planner.nodesOf(id, stat)}</span>${has(target) && goal()}</div>
        ${controls(`node-${id}-${stat}`, id, stat, name, { manual: state.manual, shown: state.manual ? count : target ?? count, low: 0, high: max ?? planner.nodesOf(id, stat), target, placeholder: count, off: (target ?? count) <= 0, maximum: max })}
        ${boards.length > 1 && html`<div class="bp-boards" title="${T(state.manual ? 'Geplant / vorhanden' : 'Geplant / höchstens möglich mit den übrigen Punkten')}">${boards.map(b => planner.nodesOf(id, stat, b.id) === 0
            ? html`<span class="none"><small>${L(b.name)}</small><b>—</b></span>` : html`<span><small>${L(b.name)}</small><b>${countOf(route, stat, b.id)}<i> / ${state.manual ? planner.nodesOf(id, stat, b.id) : maxima[stat]?.[b.id] ?? '…'}</i></b></span>`)}</div>`}
        <div class="sp-total"><small>${T('In der Route')} <b>${count}</b></small><small><b>${amounts.join(' / ')}</b></small></div>
        ${short(state, target, count, max)}</article>`;
}

function skillCards(planner, state) {
    const { id, boards, route, maxima, skills } = state, { kinds } = planner.catalog, chosen = new Set(route?.ids), found = new Map();
    for (const board of boards) for (const n of board.nodes) {
        const key = kinds[n[3]].key, skill = key ? skillOfKey(key) : null;
        if (skill !== null) found.set(skill, [...found.get(skill) ?? [], { board, node: n, kind: kinds[n[3]] }]);
    }
    if (found.size === 0) return null;
    return html`<div class="bp-skills-head"><h4>Skill Nodes</h4><small>${T('Gib an, wie viele Nodes du je Skill möchtest. Der Rechner sucht die günstigsten Boards dafür aus.')}</small></div>
        <div class="bp-skills">${[...found].sort((a, b) => skillName(planner, a[0]).localeCompare(skillName(planner, b[0]), getLanguage())).map(([skill, nodes]) => {
            const key = skillKey(skill), name = skillName(planner, skill), needed = Math.min(nodes.length, planner.needed(id, skill)), set = planner.target(id, key), target = set > needed ? set : null;
            const found = maxima[key]?.all, max = has(found) ? Math.max(found, needed) : null, count = countOf(route, key), shown = target ?? Math.max(count, needed), level = planner.solution?.levels[skill];
            return html`<article data-key="${id}-${skill}" data-board-skill="${skill}" class="${has(target) ? 'target' : needed > 0 ? 'planned' : ''}">
                <div class="bp-skill-name"><strong>${name}</strong><span>${state.manual ? html`<b>${count}</b>` : html`${T('Max.')} <b>${max ?? '…'}</b>`} / ${nodes.length}</span>${has(target) && goal()}</div>
                ${controls(`node-${id}-${skill}`, id, key, name, { manual: state.manual, shown, low: needed, high: max ?? nodes.length, target, placeholder: shown, off: !has(target), maximum: max })}
                <div class="bp-skill-nodes">${nodes.map(({ board, node, kind }) => {
                    const mark = !chosen.has(node[0]) ? null : skill in skills ? 'yes' : 'way';
                    return html`<span ${mark && html`data-planned="${mark}"`} title="${L(board.name)} · ${T(mark === null ? 'Nicht in der Route' : mark === 'way' ? 'Liegt auf dem Weg' : 'In der Route')}"><i style="background-image:url('${frame(kind)}')"><img alt="" src="${icon(planner, skill)}"></i><small>${L(board.name)}</small></span>`;
                })}</div>
                <div class="sp-total"><small>${T('In der Route')} <b>${count}</b></small>${needed > 0 && html`<small>Skill Planner <b>${needed}</b></small>`}${level && html`<small>Level <b>${totalOf(level) - level.board + count}</b></small>`}</div>
                ${short(state, target, count, max)}</article>`;
        })}</div>`;
}
