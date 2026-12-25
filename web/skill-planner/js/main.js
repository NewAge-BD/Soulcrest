import { html, render, watchTyping } from './dom.js';
import { T, F, L, getLanguage, setLanguage, useTexts, missing } from './i18n.js';
import { Pool } from './pool.js';
import { Planner } from './planner.js';
import { cleanPlan, encodePlan, decodePlan, emptyPlan } from './share.js';
import { EMPTY, bind, clear, itemsFor, preset, resize, setPhilosopher } from './gear.js';
import { skillsView } from './view-skills.js';
import { totalOf } from './skills.js';
import { gearView } from './view-gear.js';
import { arcanaView } from './view-arcana.js';
import { boardsView } from './view-boards.js';
import { groupOf } from './boards.js';
import { skillInfo } from './view-info.js';
import { has, number } from './view-common.js';
import { stigmaOf } from './stigma.js';
import * as boardView from '../daevanion-board-view.js';

const TABS = [['skill-planner', 'Skill Planner', 'planner.svg'], ['gear', 'Gear', 'gear.png'], ['arcana', 'Arcana', 'arcana.svg'], ['daevanion', 'Daevanion Boards', 'daevanion.png']];
const page = document.getElementById('app');
const ui = { family: '', arcanaError: null, storageError: false, builds: false, copied: false, message: null, confirm: null, name: '' };

// ---- Storage: everything stays in this browser ----
const KEY = 'soulcrest-skill-planner';
function read(name, fallback) {
    try { return JSON.parse(localStorage.getItem(`${KEY}:${name}`)) ?? fallback; } catch { return fallback; }
}
function write(name, value) {
    try { localStorage.setItem(`${KEY}:${name}`, JSON.stringify(value)); ui.storageError = false; } catch { ui.storageError = true; }
    return !ui.storageError;
}
const presets = () => { const saved = read('builds', []); return Array.isArray(saved) ? saved.filter(b => b && typeof b.name === 'string') : []; };

/** The saved build this class was last loaded from or saved as; its Stigma levels follow the cards. */
const selected = (job = planner.job) => { const name = read(`build:${job}`, null); return presets().some(b => b.job === job && b.name === name) ? name : null; };
const select = (job, name) => write(`build:${job}`, name);
function setStigma(id, level) {
    planner.setStigma(id, level);
    // All levels at once: they share one amount of shards.
    const name = selected();
    if (name) write('builds', presets().map(b => b.name === name ? { ...b, plan: { ...b.plan, stigma: planner.plan.stigma } } : b));
}

const load = async file => {
    const response = await fetch(new URL(file, import.meta.url));
    if (!response.ok) throw new Error(`${file}: ${response.status}`);
    return response.json();
};

let catalog, usage, infos, planner, waiting = false, attached = null;

function changed() {
    if (waiting) return;
    waiting = true;
    // Maxima arrive one by one; many of them share one repaint.
    setTimeout(() => { waiting = false; paint(); }, 30);
}
const save = () => write(`plan:${planner.job}`, planner.plan);
const isEmpty = plan => JSON.stringify(plan) === JSON.stringify(emptyPlan());

function paint() {
    document.documentElement.lang = getLanguage();
    document.title = `Soulcrest Skill Planner · ${L(planner.owner.name)}`;
    const { section } = planner;
    render(page, html`
        <header class="topbar web-top"><span class="brand"><img class="brand-logo" src="soulcrest.png" alt="">Soulcrest <small>Skill Planner</small></span><span class="spacer"></span>
            <button type="button" class="btn" aria-expanded="${ui.builds}" data-act="builds">${T('Gespeicherte Builds')}</button>
            <button type="button" class="btn ${ui.copied ? 'web-done' : ''}" data-act="share">${ui.copied ? '✓ ' + T('Link kopiert') : T('Link kopieren')}</button>
            <div class="web-language" role="group" aria-label="${T('Sprache')}">${['en', 'de'].map(id => html`<button type="button" aria-pressed="${getLanguage() === id}" data-act="language" data-language="${id}">${id.toUpperCase()}</button>`)}</div></header>
        <main>
            <nav class="web-classes" aria-label="${T('Klasse')}">${catalog.classes.map(job => html`<button type="button" aria-pressed="${job.id === planner.job}" data-act="class" data-job="${job.id}"><img src="class-icons/${job.id}.png" alt=""><span>${L(job.name)}</span></button>`)}</nav>
            ${ui.message && html`<div class="sp-alert web-message" role="status">${T(ui.message)}<button type="button" class="btn small" data-act="dismiss" aria-label="${T('Schließen')}">×</button></div>`}
            ${ui.storageError && html`<div class="sp-alert" role="alert">${T('Dein Browser speichert den Plan nicht. Sichere ihn über „Link kopieren“.')}</div>`}
            ${ui.link && html`<div class="sp-alert web-message"><label>${T('Kopieren nicht möglich. Markiere den Link und kopiere ihn selbst:')} <input id="share-link" type="text" readonly value="${ui.link}"></label><button type="button" class="btn small" data-act="dismiss" aria-label="${T('Schließen')}">×</button></div>`}
            ${ui.builds && builds()}
            <nav class="cw-tabs" aria-label="${T('Bereiche')}">${TABS.map(([id, label, image]) => html`<button type="button" class="${id === section ? 'selected' : ''}" aria-pressed="${id === section}" data-act="tab" data-tab="${id}"><img src="combat-icons/${image}" alt="">${label}</button>`)}</nav>
            <div data-key="view-${section}" class="web-view">${section === 'skill-planner' ? skillsView(planner) : section === 'gear' ? gearView(planner, usage, ui.confirm === 'top-preset') : section === 'arcana' ? arcanaView(planner, ui.arcanaError) : boardsView(planner, ui.family)}</div>
        </main>
        <footer class="web-footer"><p>${T('Alles wird in deinem Browser berechnet und gespeichert. Es werden keine Eingaben übertragen.')}</p>
            <p>${T('Soulcrest nutzt Daten von')} <a href="https://aion2.gaming.tools/" target="_blank" rel="noopener noreferrer">aion2.gaming.tools</a> · ${T('Ausrüstung und Soulbind-Tabellen:')} GameWith · ${T('Ranglisten:')} <a href="https://aion2data.com/" target="_blank" rel="noopener noreferrer">aion2data.com</a></p>
            <p>${T('Inoffizielles Fanprojekt. Aion 2 und alle Spielgrafiken sind Eigentum von NCSOFT. Soulcrest ist nicht mit NCSOFT verbunden.')}</p>
            <p><a href="https://github.com/NewAge-BD/Soulcrest" target="_blank" rel="noopener noreferrer">${T('Quellcode auf GitHub')}</a>, ${T('Lizenz:')} <a href="https://github.com/NewAge-BD/Soulcrest/blob/main/LICENSE.md" target="_blank" rel="noopener noreferrer">PolyForm Noncommercial 1.0.0</a> ${T('(nicht kommerziell). Spielinhalte und die Daten von aion2.gaming.tools sind davon ausgenommen.')}</p></footer>`);
    const element = page.querySelector('[data-board-viewer]');
    if (attached && attached !== element) boardView.detach(attached);
    if (element && attached !== element) boardView.attach(element);
    attached = element;
    if (missing.size > 0) { console.warn('Untranslated:', [...missing]); missing.clear(); }
}

function builds() {
    const saved = presets(), chosen = Object.fromEntries(catalog.classes.map(c => [c.id, selected(c.id)]));
    return html`<section class="web-builds" aria-label="${T('Gespeicherte Builds')}">
        <form data-submit="save-build"><label>${F('Aktuellen Plan ({0}) speichern als', L(planner.owner.name))} <input id="build-name" type="text" maxlength="60" required placeholder="${T('Name')}" value="${ui.name}" data-change="build-name"></label>
            <button type="submit" class="btn primary">${T(ui.confirm === 'save' ? 'Vorhandenen Build ersetzen' : 'Speichern')}</button></form>
        ${saved.length === 0 ? html`<small>${T('Noch keine Builds gespeichert.')}</small>` : html`<ul>${saved.map((build, i) => html`<li data-key="build-${build.name}"><img src="class-icons/${catalog.classes.some(c => c.id === build.job) ? build.job : 'Gladiator'}.png" alt=""><span>${build.name} ${build.job in chosen && chosen[build.job] === build.name && html`<small>${T('Ausgewählt')}</small>`}</span>
            <button type="button" class="btn small" data-act="load-build" data-index="${i}">${T(ui.confirm === 'load-' + i ? 'Aktuellen Plan ersetzen?' : 'Laden')}</button>
            <button type="button" class="btn small ${ui.confirm === 'delete-' + i ? 'danger' : ''}" data-act="delete-build" data-index="${i}">${T(ui.confirm === 'delete-' + i ? 'Wirklich löschen?' : 'Löschen')}</button></li>`)}</ul>`}
    </section>`;
}

/** The second click on the same button confirms. */
function confirmed(key) {
    const sure = ui.confirm === key;
    ui.confirm = sure ? null : key;
    return sure;
}

function openClass(job, plan) {
    ui.arcanaError = null;
    write('class', job);
    return planner.open(job, plan ?? cleanPlan(catalog, job, read(`plan:${job}`, {})));
}
const editGear = (piece, change) => planner.submit(bind(planner.editing, piece, change(planner.editing.gear[piece] ?? EMPTY)));
function setArcana(id, text) {
    ui.arcanaError = null;
    const level = text.trim() === '' ? null : number(text);
    if (text.trim() !== '' && !planner.allowed?.[id].includes(level)) { ui.arcanaError = id; changed(); return; }
    planner.edit(id, 'arcana', level);
}

// ---- Skill description, opened by the "?" of a skill card ----
const dialog = document.body.appendChild(document.createElement('dialog'));
dialog.className = 'si-dialog';
dialog.setAttribute('aria-labelledby', 'skill-info-title');
function showInfo(id) {
    const row = planner.solution?.levels[id], planned = planner.pin(id).target ?? (row ? totalOf(row) : 1);
    render(dialog, skillInfo(planner.skills.find(s => s.id === id), infos[id], planned));
    dialog.showModal();
}
function showStigma(id) {
    const skill = stigmaOf(catalog, planner.job).find(s => s.id === id);
    render(dialog, skillInfo(skill, skill, planner.plan.stigma[id] ?? 0, true));
    dialog.showModal();
}
dialog.addEventListener('click', ({ target }) => { if (target === dialog || target.closest('[data-info]')) dialog.close(); });

const actions = {
    info: ({ id }) => showInfo(+id),
    async class({ job }) { await planner.settled(); if (job !== planner.job) openClass(job); },
    tab: ({ tab }) => { write('tab', tab); planner.show(tab); },
    language: ({ language }) => { setLanguage(language); write('language', language); changed(); },
    dismiss: () => { ui.message = ui.link = null; changed(); },
    suggestion: () => planner.submit(planner.suggestion.build),
    minimum: () => { planner.minimum = null; planner.findMinimum(); changed(); },
    reset: () => planner.submit({ skills: {}, gear: planner.editing.gear }),
    target: ({ id, level }) => planner.edit(+id, 'target', level === '' ? null : +level),
    unpin: ({ id, field }) => planner.edit(+id, field, null),
    'stigma-info': ({ id }) => showStigma(+id),
    stigma: ({ id, level }) => setStigma(+id, +level),
    'clear-stigma': () => setStigma(),
    arcana: ({ id, level }) => setArcana(+id, level),
    'clear-arcana': () => { ui.arcanaError = null; planner.clearArcana(); },
    'clear-gear': () => planner.submit({ skills: planner.editing.skills, gear: {} }),
    'top-preset': () => {
        if (Object.keys(planner.editing.gear).length > 0 && !confirmed('top-preset')) { changed(); return; }
        ui.confirm = null;
        let next = planner.editing;
        for (const piece of [...catalog.active, ...catalog.passive]) next = bind(next, piece, preset(catalog, usage, planner.job, piece, next.gear[piece]));
        planner.submit(next);
    },
    'auto-piece': ({ piece }) => editGear(piece, gear => ({ ...gear, lines: gear.lines.map(line => line === '-' ? '' : line) })),
    'clear-piece': ({ piece }) => editGear(piece, clear),
    board: ({ family }) => { ui.family = family; changed(); },
    nodes: ({ group, stat, count }) => planner.setNodes(group, stat, has(skillOf(stat)) ? skillOf(stat) : null, count === '' ? null : +count),
    points: ({ group, points }) => planner.setPoints(group, points === undefined ? null : +points),
    'clear-boards': ({ group }) => planner.clearBoards(group),
    'undo-node': ({ group }) => planner.undoNode(group),
    'calculate-again': ({ group }) => planner.calculateAgain(group),
    retry: ({ group }) => planner.retry(group),
    builds: () => { ui.builds = !ui.builds; ui.confirm = null; changed(); },
    async share() {
        await planner.settled();
        const link = new URL(location.href);
        link.hash = 'plan=' + await encodePlan(planner.job, planner.plan);
        try { await navigator.clipboard.writeText(link.href); ui.copied = true; ui.link = null; setTimeout(() => { ui.copied = false; changed(); }, 2500); }
        catch { ui.link = link.href; }
        changed();
    },
    async 'load-build'({ index }) {
        await planner.settled();
        const build = presets()[index], plan = build && cleanPlan(catalog, build.job, build.plan);
        if (!plan) return;
        const current = build.job === planner.job ? planner.plan : cleanPlan(catalog, build.job, read(`plan:${build.job}`, {}));
        // Only a plan that is not saved anywhere else needs a second click.
        const safe = isEmpty(current) || presets().some(b => b.job === build.job && JSON.stringify(cleanPlan(catalog, b.job, b.plan)) === JSON.stringify(cleanPlan(catalog, b.job, current)));
        if (safe || confirmed('load-' + index)) { ui.confirm = null; ui.builds = false; write(`plan:${build.job}`, plan); select(build.job, build.name); openClass(build.job, plan); }
        changed();
    },
    'delete-build': ({ index }) => { if (confirmed('delete-' + index)) write('builds', presets().filter((_, i) => i !== +index)); changed(); }
};
const skillOf = key => key.startsWith('skill:') ? +key.slice(6) : null;

const changes = {
    pin: (value, { skill, field }) => { const level = value.trim() === '' ? null : number(value); planner.edit(+skill, field, value.trim() === '' ? null : level ?? -1); },
    // An entry that is no whole number leaves the level as it is.
    stigma: (value, { skill }) => { const level = value.trim() === '' ? 0 : number(value); if (level !== null) setStigma(+skill, level); },
    arcana: (value, { skill }) => setArcana(+skill, value),
    set: (value, { card }) => planner.selectSet(card, value),
    item: (value, { piece }) => editGear(piece, gear => {
        const item = itemsFor(catalog, planner.job, piece).find(i => i.name === value);
        return item ? resize({ ...gear, item: value }, item.slots) : { ...gear, item: '' };
    }),
    slots: (value, { piece }) => editGear(piece, gear => resize(gear, +value)),
    line: (value, { piece, slot }) => editGear(piece, gear => +slot === gear.lines.length ? setPhilosopher(gear, value) : { ...gear, lines: gear.lines.map((line, i) => i === +slot ? value : line) }),
    philosopher: (_, { piece }, checked) => editGear(piece, gear => setPhilosopher(gear, checked ? '' : '-')),
    points: (value, { group }) => planner.setPoints(group, number(value)),
    nodes: (value, { group, stat }) => planner.setNodes(group, stat, skillOf(stat), number(value)),
    'build-name': value => { ui.name = value; ui.confirm = null; }
};

page.addEventListener('click', ({ target }) => {
    const button = target.closest('[data-act]');
    if (!button || button.disabled) return;
    if (!button.dataset.act.endsWith('-build') && button.dataset.act !== 'top-preset') ui.confirm = null;
    actions[button.dataset.act](button.dataset);
});
// Nodes on a board: the left button adds, the right one removes, a tap switches. Moving the board changes nothing.
let press = null;
page.addEventListener('pointerdown', ({ pointerType, clientX: x, clientY: y }) => { press = { touch: pointerType !== 'mouse', x, y }; }, true);
function editNode(event, add) {
    if (!event.target.closest('[data-board-viewer]') || event.target.closest('button')) return;
    if (!add) event.preventDefault();
    if (!press || !add && press.touch || Math.hypot(event.clientX - press.x, event.clientY - press.y) > 5) return;
    // The viewer captures the pointer, so the node is looked up by its place.
    const id = +document.elementFromPoint(event.clientX, event.clientY)?.closest('[data-node]')?.dataset.node;
    const board = id && planner.owner.boards.find(b => b.nodes.some(n => n[0] === id));
    if (!board) return;
    const group = groupOf(board.family);
    planner.editNode(group, id, press.touch ? !planner.shownRoute(group)?.ids.includes(id) : add);
}
page.addEventListener('click', event => editNode(event, true));
page.addEventListener('contextmenu', event => editNode(event, false));
watchTyping(page);
// A slider shows its number while it moves; the plan follows when it is released.
page.addEventListener('input', ({ target }) => { if (target.dataset.shows) document.getElementById(target.dataset.shows).value = target.value; });
page.addEventListener('change', ({ target }) => {
    if (target.dataset.change) changes[target.dataset.change](target.value, target.dataset, target.checked);
    changed();
});
page.addEventListener('submit', async event => {
    event.preventDefault();
    const name = page.querySelector('#build-name').value.trim();
    if (!name) return;
    await planner.settled();
    const others = presets().filter(b => b.name !== name);
    if (others.length < presets().length && !confirmed('save')) { changed(); return; }
    if (write('builds', [...others, { name, job: planner.job, plan: planner.plan }].sort((a, b) => a.name.localeCompare(b.name)))) { select(planner.job, name); ui.name = ''; ui.message = 'Build gespeichert.'; }
    ui.confirm = null;
    changed();
});
page.addEventListener('focusin', ({ target }) => { if (target.id === 'share-link') target.select(); });

async function openLink() {
    const text = /^#plan=(.+)$/.exec(location.hash)?.[1];
    if (!text) return false;
    history.replaceState(null, '', location.pathname + location.search);
    const shared = await decodePlan(catalog, text);
    if (!shared) { ui.message = 'Der Link enthält keinen lesbaren Plan.'; return false; }
    await planner.settled();
    // The own plan of this class is kept as a saved build before the shared one takes its place.
    const own = cleanPlan(catalog, shared.job, read(`plan:${shared.job}`, {}));
    let kept = true;
    if (!isEmpty(own) && JSON.stringify(own) !== JSON.stringify(shared.plan)) {
        const label = `${T('Vor dem Link')} · ${L(catalog.classes.find(c => c.id === shared.job).name)} · ${new Date().toLocaleString(getLanguage())}`;
        kept = write('builds', [...presets(), { name: label, job: shared.job, plan: own }]);
        ui.message = kept ? 'Geteilter Plan geöffnet. Dein bisheriger Plan liegt unter „Gespeicherte Builds“.'
            : 'Geteilter Plan geöffnet. Dein bisheriger Plan konnte nicht als Build gesichert werden und wird bei der nächsten Änderung ersetzt.';
    } else ui.message = 'Geteilter Plan geöffnet.';
    // The shared plan belongs to none of the saved builds.
    select(shared.job, null);
    if (kept) write(`plan:${shared.job}`, shared.plan);
    openClass(shared.job, shared.plan);
    return true;
}
addEventListener('hashchange', () => { if (planner) openLink().then(changed); });

try {
    const [data, texts, top, skills, stigma] = await Promise.all([load('../data/catalog.json'), load('../data/texts.en.json'), load('../data/top-players.json'), load('../data/skill-info.json'), load('../data/stigma-skills.json')]);
    usage = top;
    infos = skills;
    catalog = { ...data, stigma };
    useTexts(texts);
    setLanguage(read('language', 'en'));
    const pool = new Pool(() => {
        const worker = new Worker(new URL('./worker.js', import.meta.url), { type: 'module' });
        worker.postMessage({ catalog: data });
        return worker;
    }, Math.max(1, Math.min(8, (navigator.hardwareConcurrency || 2) - 1)));
    planner = new Planner(catalog, pool, changed, save);
    const tab = read('tab', TABS[0][0]), job = read('class', catalog.classes[0].id);
    planner.section = TABS.some(([id]) => id === tab) ? tab : TABS[0][0];
    if (!await openLink()) openClass(catalog.classes.some(c => c.id === job) ? job : catalog.classes[0].id);
    changed();
} catch (error) {
    console.error(error);
    page.textContent = 'The planner could not be loaded. Please reload the page. / Der Planner konnte nicht geladen werden. Bitte lade die Seite neu.';
}
