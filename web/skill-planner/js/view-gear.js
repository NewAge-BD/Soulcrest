import { T, F, L, getLanguage, html, flag, status, skillName, icon } from './view-common.js';
import { itemsByUse, typeOf, chance, philosopherActive, EMPTY } from './gear.js';
import { skillId } from './skills.js';

const LABELS = { weapon: ['Waffe'], guard: ['Guard', '', true], ring1: ['Ring', ' I', true], ring2: ['Ring', ' II', true], helm: ['Helm'], pauldrons: ['Schultern'], top: ['Brust'],
    gloves: ['Handschuhe'], legs: ['Beine'], shoes: ['Stiefel'], cloak: ['Umhang'], necklace: ['Halskette'], earrings1: ['Ohrring', ' I'], earrings2: ['Ohrring', ' II'] };
export const pieceLabel = piece => { const [name, suffix = '', fixed] = LABELS[piece]; return (fixed ? name : T(name)) + suffix; };
const share = value => value < .01 ? '< 1%' : Math.round(value * 100) + '%';
const percent = value => value === null ? '—' : value.toFixed(3) + '%';

export function gearView(planner, usage, confirming) {
    const top = usage?.classes[planner.job];
    return html`<section class="arc sp" data-gear>
        <header><h2><img src="combat-icons/gear.png" alt=""> Gear</h2>
            ${top && html`<button type="button" class="btn primary" ${flag('disabled', planner.checking)} data-act="top-preset">${T(confirming ? 'Aktuelles Gear ersetzen?' : 'Top-100-Vorlage')}</button>`}
            <button type="button" ${flag('disabled', planner.checking || Object.keys(planner.build.gear).length === 0)} data-act="clear-gear">${T('Gear zurücksetzen')}</button></header>
        ${status(planner)}
        <small>${top ? F(top.sampled ? 'Für diese Klasse gibt es noch keine Rangliste. Die Vorlage nutzt die {0} stärksten von {2} zufällig gewählten Charakteren auf Level 45 nach Combat Power (Stand {1}). Wo sie im Schnitt Skills haben, bleibt der Slot automatisch.'
            : 'Die Vorlage setzt die häufigsten Soulbinds der {0} stärksten Charaktere dieser Klasse nach Combat Power (Stand {1}). Wo sie im Schnitt Skills haben, bleibt der Slot automatisch.',
            top.players, new Date((top.read ?? usage.read) + 'T12:00').toLocaleDateString(getLanguage()), top.sampled?.toLocaleString(getLanguage()))
            : T('Für diese Klasse gibt es noch keine Rangliste und damit keine Vorlage.')}</small>
        ${[true, false].map(active => html`<div class="arc-title"><h3>Gear · ${T(active ? 'Aktive Skills' : 'Passive Skills')}</h3>
            <small>${T('„Automatischer Skill-Slot“ gibt einen Platz für den Planner frei. Jeder Skill zählt einmal pro Teil.')}</small></div>
            <div class="sg-grid">${planner.catalog[active ? 'active' : 'passive'].map(piece => pieceCard(planner, piece, active, usage))}</div>`)}
    </section>`;
}

function pieceCard(planner, piece, active, usage) {
    const { catalog } = planner, name = pieceLabel(piece), type = typeOf(piece), gear = planner.editing.gear[piece] ?? EMPTY;
    const { worn, others } = itemsByUse(catalog, usage, planner.job, piece), items = [...worn, ...others], item = items.find(i => i.name === gear.item);
    const skills = planner.skills.filter(s => s.active === active), computed = planner.checking ? null : planner.solution?.gear[piece];
    const lines = [...gear.lines, gear.philosopher ?? '-'], targets = lines.map((line, i) => line === '' && computed?.[i] > 0 ? String(computed[i]) : line);
    const chances = targets.map(target => target === '' || target === '-' ? null : { value: chance(catalog, type, target, skills.length) }).filter(Boolean);
    // Skill slots are listed below the attributes, as in the app.
    const isSkill = i => targets[i] === '' || skillId(targets[i]) > 0, slots = gear.lines.map((_, i) => i);
    const order = [...slots.filter(i => !isSkill(i)), ...slots.filter(isSkill)];
    return html`<article class="sg-card ${item?.grade === 'Heroic' ? 'heroic' : ''}" data-key="${planner.job}-${piece}" data-gear-piece="${piece}">
        <div class="sg-head ${item ? item.grade === 'Heroic' ? 'heroic' : '' : 'empty'}">
            <strong title="${item?.name ?? name}">${item?.name ?? name}</strong>
            <div class="sg-info">${item && html`<b>${item.level}</b>`}
                ${chances.length > 0 && html`<small class="sg-odds" title="${T('Summe der Einzelchancen')}">Σ ${percent(chances.some(c => c.value === null) ? null : chances.reduce((sum, c) => sum + c.value, 0))}</small>`}</div>
            ${item && html`<img src="${item.image}" alt="" loading="lazy">`}
        </div>
        <div class="web-piece"><label class="web-item"><span>${name}</span>
            <select data-value="${gear.item}" data-change="item" data-piece="${piece}"><option value="">${T('Manuell')}</option>
                ${worn.length > 0 && html`<optgroup label="${T('Top 100 · nach Häufigkeit')}">${worn.map(i =>
                    html`<option value="${i.name}">${share(i.share)} · ${i.name} · Lv. ${i.level} · ${i.slots} Slots</option>`)}</optgroup>`}
                ${[...new Set(others.map(i => i.grade))].map(grade => html`<optgroup label="${grade}">${others.filter(i => i.grade === grade).map(i =>
                    html`<option value="${i.name}">${i.name} · Lv. ${i.level} · ${i.slots} Slots</option>`)}</optgroup>`)}</select></label>
            <div class="sg-count">${item ? html`<small>${gear.lines.length} Slots</small>` : html`<label>Slots <select data-value="${gear.lines.length}" data-change="slots" data-piece="${piece}">
                ${[0, 1, 2, 3, 4, 5, 6].map(i => html`<option value="${i}">${i}</option>`)}</select></label>`}
                <button type="button" ${flag('disabled', gear.lines.length === 0)} data-act="auto-piece" data-piece="${piece}" title="${T('Alle Slots dieses Teils automatisch verteilen')}">Auto</button>
                <button type="button" ${flag('disabled', lines.every(line => line === '-'))} data-act="clear-piece" data-piece="${piece}">${T('Ziele leeren')}</button></div></div>
        ${order.map(i => slot(planner, { piece, name, type, skills, lines, targets, i }))}
        <div class="sg-philosopher"><label title="${T('Nur ankreuzen, wenn der Slot im Spiel freigeschaltet ist oder werden soll.')}">
            <input type="checkbox" ${flag('checked', philosopherActive(gear))} data-change="philosopher" data-piece="${piece}" aria-label="${name}: Philosopher · ${T('Slot aktiv')}"> Philosopher</label></div>
        ${philosopherActive(gear) && slot(planner, { piece, name, type, skills, lines, targets, i: gear.lines.length, extra: true })}
    </article>`;
}

function slot(planner, { piece, name, type, skills, lines, targets, i, extra = false }) {
    const line = lines[i], target = targets[i], assigned = skillId(target), automatic = line === '';
    const taken = extra ? [] : targets.filter((_, j) => j !== i), open = target === '' || target === '-';
    const names = Object.keys(planner.catalog.weights[type]).sort();
    return html`<div class="sg-line ${extra ? 'extra' : ''} ${assigned ? 'roll' : ''} ${open ? '' : 'planned'}" data-key="${piece}-${extra ? 'extra' : i}" data-automatic="${automatic ? 'yes' : 'no'}">
        <b class="sg-marker">${open ? '' : '◆'}</b>
        ${assigned > 0 && html`<img src="${icon(planner, assigned)}" alt="">`}
        <select data-value="${line}" data-change="line" data-piece="${piece}" data-slot="${i}" aria-label="${name} · ${extra ? 'Philosopher' : i + 1}">
            <option value="" class="sg-planner">⚙︎ ${automatic && assigned ? skillName(planner, assigned) + ' · ' + T('Automatisch') : T('Automatischer Skill-Slot')}</option>
            <option value="-">${T('Kein Ziel')}</option>
            <optgroup label="${T('Attribut reservieren')}">${names.filter(stat => !taken.includes(stat)).map(stat => html`<option value="${stat}">${stat}</option>`)}</optgroup>
            <optgroup label="${T('Skill fixieren')}">${skills.filter(s => !taken.includes(String(s.id))).map(s => html`<option value="${s.id}">${L(s.name)}</option>`)}</optgroup></select>
        <small title="${T('Chance je Roll auf einem leeren Slot')}">${open ? '—' : percent(chance(planner.catalog, type, target, skills.length))}</small></div>`;
}
