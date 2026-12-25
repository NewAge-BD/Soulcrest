import { T, F, L, html, flag, has, score } from './view-common.js';
import { stigmaOf, shardsOf, scoreOf, spentShards, affordable, maximumLevel, MAXIMUM_SHARDS } from './stigma.js';
import { at, time, specialtyText } from './view-info.js';

/** The Stigma skills of the class below the passive skills. For information only. */
export function stigmaView(planner) {
    const { catalog, job, plan: { stigma: levels } } = planner, spent = spentShards(catalog, levels);
    return html`<div class="arc-title" data-stigma-skills><h3>${T('Stigma-Skills')}</h3><small>${T('Nur zur Information. Der Rechner berücksichtigt sie nicht.')}</small></div>
        <div class="sp-budget sp-stigma">
            <div class="${spent > MAXIMUM_SHARDS ? 'short' : ''}" data-stigma-shards="${spent}"><small>${T('Stigmasplitter')}</small><strong>${spent} <small>/ ${MAXIMUM_SHARDS}</small></strong><progress value="${Math.min(spent, MAXIMUM_SHARDS)}" max="${MAXIMUM_SHARDS}"></progress></div>
            <div><button type="button" ${flag('disabled', Object.keys(levels).length === 0)} data-act="clear-stigma" title="${T('Alle eingetragenen Stigma-Ziele entfernen')}">${T('Ziele zurücksetzen')}</button></div>
        </div>
        <div class="sp-grid">${stigmaOf(catalog, job).map(skill => card(catalog, levels, skill))}</div>`;
}

function card(catalog, levels, skill) {
    const { id } = skill, name = L(skill.name), target = levels[id], level = target ?? 0, max = affordable(catalog, levels, id);
    const cooldown = at(skill.cooldowns ?? skill.cooldown, level), shards = shardsOf(catalog, level);
    const button = (value, label, sign, off, css) => html`<button type="button" class="${css}" ${flag('disabled', off)} data-act="stigma" data-id="${id}" data-level="${value}" title="${T(label)}" aria-label="${name}: ${T(label)}">${sign}</button>`;
    return html`<article data-key="stigma${id}" data-stigma-skill="${id}" class="${has(target) ? 'target' : ''}">
        <div class="sp-name"><img alt="" src="${skill.icon}"><strong>${name}</strong><button type="button" class="si-open" data-act="stigma-info" data-id="${id}" title="${T('Skillbeschreibung')}" aria-label="${name}: ${T('Skillbeschreibung')}">?</button><span>${T('Max.')} <b>${max}</b></span></div>
        <div class="sp-target"><label for="stigma-${id}">${T('Ziellevel')}</label>
            ${button(level - 1, 'Level senken', '−', level <= 0)}
            <input id="stigma-${id}" type="number" min="0" max="${Math.max(max, level)}" placeholder="0" value="${target}" data-change="stigma" data-skill="${id}">
            ${button(level + 1, 'Level erhöhen', '+', level >= max)}
            ${button(max, 'Höchstwert als Ziel setzen', 'Max', level >= max, 'max')}
            ${button(0, 'Ziel entfernen', '×', !has(target))}</div>
        <div class="sp-marks">${skill.specialties.map(([mark]) => html`<button type="button" ${flag('disabled', level < mark && max < mark)} class="${level >= mark ? 'met' : ''}" data-act="stigma" data-id="${id}" data-level="${mark}" title="${specialtyText(skill, mark)}" aria-label="${name}: ${T('Ziellevel')} ${mark}">${level >= mark ? '✓' : '◇'} ${mark}</button>`)}</div>
        <div class="sp-total" data-stigma-score="${scoreOf(catalog, level)}"><small title="${F('Combat Score von Level 0 bis Level {0} zusammen. Gemessen an drei Stigma-Skills des Clerics, für die übrigen angenommen.', level)}"><img class="cp-icon" src="combat-icons/combat-score.png" alt="">Combat Score <b>${score(scoreOf(catalog, level))}</b></small>
            ${level < maximumLevel(catalog) && html`<small>${T('Nächste Stufe')} <b>${score(scoreOf(catalog, level + 1) - scoreOf(catalog, level))}</b></small>`}</div>
        <div class="sp-total"><small>${T('Stigmasplitter')} <b>${shards}</b></small>
            ${level < maximumLevel(catalog) && html`<small>${T('Nächste Stufe')} <b>${shardsOf(catalog, level + 1) - shards}</b></small>`}
            ${cooldown > 0 && html`<small>${T('Abklingzeit')} <b>${time(cooldown)}</b></small>`}</div>
    </article>`;
}
