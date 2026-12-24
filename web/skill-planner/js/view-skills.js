import { T, F, L, html, flag, has, score, points, combatScore, status, minimum, ESTIMATED } from './view-common.js';
import { totalOf, costOf } from './skills.js';
import { at } from './view-info.js';
import { MAXIMUM_COOLDOWN } from './share.js';

export function skillsView(planner, infos, build) {
    const { catalog, solution } = planner, spent = points(planner);
    return html`<section class="arc sp" data-skill-planner>
        <header><h2><img src="combat-icons/planner.svg" alt=""> Skill Planner</h2>
            <button type="button" ${flag('disabled', planner.checking || Object.keys(planner.editing.skills).length === 0)} data-act="reset">${T('Ziele zurücksetzen')}</button></header>
        ${status(planner)}
        ${minimum(planner)}
        ${!planner.hasAutomaticSlots && html`<div class="sp-alert sp-setup" role="note"><div>
            <b>${T('Stelle zuerst deine Ziel-Soulbinds im Gear-Tab ein.')}</b>
            <span>${T('Der Rechner kann nur Slots verteilen, die auf „Automatischer Skill-Slot“ stehen. Bisher gibt es keinen.')}</span>
            <span>${T('Du kannst dort auch Soulbinds für bestimmte Skills fest vorgeben. Der Rechner zählt sie mit, kann sie aber nicht ändern.')}</span></div>
            <button type="button" class="btn" data-act="tab" data-tab="gear">${T('Zum Gear-Tab')}</button></div>`}
        <div class="sp-budget">
            <div><small>${T('Skillpunkte')}</small><strong>${spent ?? '…'} <small>/ ${catalog.budget}</small></strong><progress value="${spent ?? 0}" max="${catalog.budget}"></progress></div>
            <div><small>Arcana</small><strong>54 <small>/ 54</small></strong></div>
            ${[['active', 'Aktive Skill-Soulbinds'], ['passive', 'Passive Skill-Soulbinds']].map(([kind, label]) => {
                const { used, capacity } = planner.soulbinds(catalog[kind]);
                return html`<div><small>${T(label)}</small><strong>${used} <small>/ ${capacity}</small></strong></div>`;
            })}
            <div><small>${T('Ziellevel')}</small><strong>${Object.values(planner.build.skills).filter(pin => has(pin.target)).length} <small>/ ${planner.skills.length}</small></strong></div>
        </div>
        <small>${T('Leere Felder bleiben automatisch. Eingetragene Beiträge sind fixiert. Das Board-Budget begrenzt die Ziellevel nicht.')}</small>
        ${[true, false].map(active => html`<div class="arc-title"><h3>${T(active ? 'Aktive Skills' : 'Passive Skills')}</h3>
            <small>${T('Basislevel')} 1 · ${T('Max. je Skill bei unveränderten übrigen Zielen')}</small></div>
            <div class="sp-grid">${planner.skills.filter(s => s.active === active).map(skill => card(planner, skill, solution?.levels[skill.id], infos[skill.id], build))}</div>`)}
    </section>`;
}

function card(planner, skill, row, info, build) {
    const { id, active } = skill, name = L(skill.name), pin = planner.pin(id), max = planner.checking ? null : planner.totals[id] ?? null;
    const total = row ? totalOf(row) : null, level = pin.target ?? total ?? 1, own = planner.plan.cooldowns[id], next = planner.catalog.scores[active ? 1 : 0].steps[(total ?? 0) + 1];
    const step = (value, label, sign, off) => html`<button type="button" ${flag('disabled', off)} data-act="target" data-id="${id}" data-level="${value}" aria-label="${name}: ${T(label)}">${sign}</button>`;
    return html`<article data-key="s${id}" data-planner-skill="${id}" class="${has(pin.target) ? 'target' : ''}">
        <div class="sp-name"><img alt="" src="${skill.icon}"><strong>${name}</strong><button type="button" class="si-open" data-act="info" data-id="${id}" title="${T('Skillbeschreibung')}" aria-label="${name}: ${T('Skillbeschreibung')}">?</button><span>${T('Max.')} <b>${max ?? '…'}</b></span></div>
        <div class="sp-target"><label for="level-${id}">${T('Ziellevel')}</label>
            ${step(level - 1, 'Level senken', '−', level <= 1)}
            <input id="level-${id}" type="number" min="1" ${has(max) && html`max="${max}"`} placeholder="${total}" value="${pin.target}" data-change="pin" data-field="target" data-skill="${id}">
            ${step(level + 1, 'Level erhöhen', '+', has(max) ? level >= max : level >= 40)}
            <button type="button" class="max" ${flag('disabled', !has(max) || pin.target === max)} data-act="target" data-id="${id}" data-level="${max}" title="${T('Höchstwert als Ziel setzen')}" aria-label="${name}: ${T('Höchstwert als Ziel setzen')}">Max</button>
            <button type="button" ${flag('disabled', !has(pin.target))} data-act="target" data-id="${id}" data-level="" title="${T('Ziel entfernen')}" aria-label="${name}: ${T('Ziel entfernen')}">×</button></div>
        ${active && html`<div class="sp-marks">${[12, 16, 20].map(mark => html`<button type="button" ${flag('disabled', has(max) && max < mark)} class="${level >= mark ? 'met' : ''}" data-act="target" data-id="${id}" data-level="${mark}" aria-label="${name}: ${T('Ziellevel')} ${mark}">${level >= mark ? '✓' : '◇'} ${mark}</button>`)}</div>`}
        ${active && html`<div class="sp-target sp-cooldown" title="${build ? F('Wird sofort im Build „{0}“ gespeichert. Leer gilt der Grundwert.', build) : T('Wird mit dem Plan gespeichert. Leer gilt der Grundwert.')}">
            <label for="cooldown-${id}">${T('Abklingzeit')} (s)</label>
            <input id="cooldown-${id}" type="number" min="0" max="${MAXIMUM_COOLDOWN}" step="any" placeholder="${at(info?.cooldowns ?? info?.cooldown, level)}" value="${own}" data-change="cooldown" data-skill="${id}">
            <button type="button" ${flag('disabled', !has(own))} data-act="clear-cooldown" data-id="${id}" title="${T('Eigene Abklingzeit entfernen')}" aria-label="${name}: ${T('Eigene Abklingzeit entfernen')}">×</button></div>`}
        <div class="sp-pins">${[['ranks', T('Ränge'), 9], ['board', 'Board', 4], ['arcana', 'Arcana', 12], ['gear', 'Gear', active ? 4 : 10]].map(([field, label, bound]) =>
            html`<label class="${has(pin[field]) ? 'fixed' : ''}">${label}
                <input type="number" min="0" max="${bound}" aria-label="${name} · ${label}" placeholder="${row?.[field] ?? '·'}" value="${pin[field]}" data-change="pin" data-field="${field}" data-skill="${id}">
                ${has(pin[field]) && html`<button type="button" title="${T('Fixierung lösen')}" aria-label="${name} · ${label}: ${T('Fixierung lösen')}" data-act="unpin" data-field="${field}" data-id="${id}">×</button>`}</label>`)}</div>
        <div class="sp-total" data-skill-score>${combatScore(planner, active, total ?? level)}
            ${row && next && html`<small title="${next[1] ? T(ESTIMATED) : ''}">${T('Nächste Stufe')} <b>${score(...next)}</b></small>`}</div>
        <div class="sp-total"><small>${T('Skillpunkte')} <b>${row && costOf(row)}</b></small><small>${T('Gesamt')} <b>${total}</b></small></div>
    </article>`;
}
