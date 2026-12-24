import { T, F, L, N, getLanguage, html, flag } from './view-common.js';

const TOP = 40;
const at = (row, level) => Array.isArray(row) ? row[level - 1] : row;

/** Numbers of the data are written the English way ("7.5", "1,200", "3s"). */
function shown(value) {
    if (value === null || value === undefined) return '?';
    if (Array.isArray(value)) {
        const [low, high, attack, hits] = value, range = (hits > 1 ? hits + ' × ' : '') + N(low) + (high && high !== low ? '–' + N(high) : '');
        return attack ? `${range} (${F('+{0} % Angriff', N(attack))})` : range;
    }
    const [, text, unit] = /^([\d,.]+)(s?)$/.exec(value) ?? [];
    return text ? N(+text.replaceAll(',', ''), { maximumFractionDigits: 2 }) + (unit && (getLanguage() === 'de' ? ' s' : 's')) : value;
}

/** Splits a game text at its values, so that they can stand out. */
const filled = (text, values, level) => text.split(/\{(\d+)\}/).map((part, i) => i % 2 ? html`<b>${shown(at(values[part], level))}</b>` : part);

/** The game's own description of a skill at one level. */
export function skillInfo(skill, info, level, planned) {
    const cooldown = at(info?.cooldown, level), cast = at(info?.cast, level), mp = at(info?.mp, level);
    const facts = [['Wirkzeit', cast === undefined ? null : cast ? shown(cast + 's') : skill.active ? T('Sofort') : null],
        ['Abklingzeit', cooldown ? shown(cooldown + 's') : null], ['MP-Kosten', mp ? N(mp) : null],
        ['Ziel', info?.range === 'self' ? T('Wirker') : null], ['Reichweite', info?.range === 'self' ? null : info?.range], ['Benötigte Waffen', info?.weapon && L(info.weapon)]].filter(([, value]) => value);
    return html`<div class="si" data-skill-info="${skill.id}">
        <header><img src="${skill.icon}" alt=""><div><h2 id="skill-info-title">${L(skill.name)}</h2>
            <p>${[T(skill.active ? 'Aktiver Skill' : 'Passiver Skill'), ...(info?.tags ?? []).map(L)].map(tag => html`<span>${tag}</span>`)}</p></div>
            <button type="button" class="btn" data-info="close" aria-label="${T('Schließen')}">×</button></header>
        <div class="si-level"><button type="button" ${flag('disabled', level <= 1)} data-info="${level - 1}" aria-label="${T('Level senken')}">−</button>
            <label>Level <input type="range" min="1" max="${TOP}" value="${level}" data-info-level aria-label="Level"></label><output>${level}</output>
            <button type="button" ${flag('disabled', level >= TOP)} data-info="${level + 1}" aria-label="${T('Level erhöhen')}">+</button>
            <small>${F('Geplant: {0}', planned)}</small></div>
        ${!info ? html`<p>${T('Für diesen Skill liegt noch kein Spieltext vor.')}</p>` : html`
            ${info.english && getLanguage() === 'de' && html`<p class="si-hint">${T('Für diese Klasse liegt bisher nur der englische Spieltext vor.')}</p>`}
            <p class="si-text">${filled(L(info.text), info.values, level)}</p>
            ${info.note && html`<p class="si-note">${L(info.note)}</p>`}
            ${info.specialties?.length > 0 && html`<h3>${T('Spezialisierungen')}</h3>
                <ol class="si-special">${info.specialties.map(([needed, ...text]) => html`<li class="${needed && level >= needed ? 'open' : ''}"><i></i><span>${L(text)}</span>
                    <small>${needed ? (level >= needed ? '✓ ' : '') + F('ab Level {0}', needed) : T('Level unbekannt')}</small></li>`)}</ol>`}
            ${facts.length > 0 && html`<dl>${facts.map(([label, value]) => html`<div><dt>${T(label)}</dt><dd>${value}</dd></div>`)}</dl>`}
            ${info.url && html`<p class="si-source">${T('Werte je Level:')} <a href="${info.url}" target="_blank" rel="noopener noreferrer">aion2data.com</a></p>`}`}
    </div>`;
}
