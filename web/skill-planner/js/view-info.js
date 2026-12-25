import { T, F, L, N, getLanguage, html } from './view-common.js';

/** Numbers of the data are written the English way ("7.5", "3s", "1min", "85~102", damage "828+131.67%" of Attack); unknown ones stay "?". */
function shown(value) {
    const german = getLanguage() === 'de', number = text => text.split('~').map(n => N(+n, { maximumFractionDigits: 2 })).join('–');
    const [, amount, unit, share] = /^(-?[\d.]+(?:~[\d.]+)?)(min|s)?(?:\+([\d.~]+)%)?$/.exec(value ?? '') ?? [];
    if (!amount) return '?';
    return number(amount) + (unit ? (german ? ' ' : '') + unit : '') + (share ? ` (+${number(share)}${german ? ' ' : ''}% ${T('Angriff')})` : '');
}
/** Values that change with the skill level are lists starting at level 1. */
export const at = (value, level) => Array.isArray(value) ? value[Math.min(Math.max(level, 1), value.length) - 1] : value;
export const time = seconds => shown(seconds >= 60 && seconds % 60 === 0 ? seconds / 60 + 'min' : seconds + 's');
/** Splits a game text at its values, so that they can stand out. */
const filled = (text, values, level) => text.split(/\{(\d+)\}/).map((part, i) => i % 2 ? html`<b>${shown(at(values[part], level))}</b>` : part);

/** The effect of the specialization of a level as plain text. */
export const specialtyText = (info, mark) => L(info.specialties.find(([level]) => level === mark).slice(1)).replace(/\{(\d+)\}/g, (_, i) => shown(at(info.values[i], mark)));

/** The game's own description of a skill, laid out like its tooltip. Automatic specializations open with the level instead of being equipped. */
export function skillInfo(skill, info, planned, automatic = false) {
    const open = info.text && Object.values(info.specialties ?? []).some(([, ...text]) => text.some(t => t.includes('?')));
    const cooldown = at(info.cooldowns ?? info.cooldown, planned);
    const facts = [['Abklingzeit', cooldown ? time(cooldown) : T('Keine')], ['MP-Kosten', info.mp ? N(info.mp) : null],
        [info.self ? 'Ziel' : 'Reichweite', info.self ? T('Wirker') : info.range ? shown(info.range + '') + (getLanguage() === 'de' ? ' m' : 'm') : null],
        ['Benötigte Waffen', info.weapon && L(info.weapon)]].filter(([, value]) => value);
    return html`<div class="si" data-skill-info="${skill.id}">
        <header><img src="${skill.icon}" alt=""><div><h2 id="skill-info-title">${L(skill.name)} <small>(+${planned})</small></h2>
            <p>${info.tags.map(tag => html`<span>${L(tag)}</span>`)}</p></div>
            <button type="button" class="btn" data-info="close" aria-label="${T('Schließen')}">×</button></header>
        ${info.chain.length > 0 && html`<div class="si-chain"><small>${T('Folgeskill')}</small>${info.chain.map(([de, en, icon]) => html`<span>${icon && html`<img src="${icon}" alt="">`}${L([de, en])}</span>`)}</div>`}
        ${!info.text ? html`<p>${T('Für diesen Skill liegt noch kein Spieltext vor.')}</p>` : html`
            <p class="si-text">${filled(L(info.text), info.values, planned)}</p>
            ${info.note && html`<p class="si-note">${L(info.note)}</p>`}
            ${info.specialties && html`<h3>${T('Spezialisierungen')}</h3>
                <ol class="si-special">${info.specialties.map(([needed, ...text]) => html`<li class="${planned >= needed ? 'open' : ''}"><i></i><span>${filled(L(text), info.values, planned)}</span>
                    <small>${(planned >= needed ? '✓ ' : '') + F('ab Level {0}', needed)}</small></li>`)}</ol>
                <p class="si-hint">${automatic ? T('Jede wird mit ihrem Level automatisch aktiv.') : T('Bis zu drei lassen sich ausrüsten. Die Plätze öffnen sich bei Level 8, 12 und 20.')}</p>`}`}
        <dl>${facts.map(([label, value]) => html`<div><dt>${T(label)}</dt><dd>${value}</dd></div>`)}</dl>
        ${info.text && html`<p class="si-hint">${F('Zahlen gelten für Skill-Level {0}. Schaden: fester Wert plus Anteil deines Angriffs, ohne weitere Boni.', Math.max(planned, 1))}${(open || info.values.some(value => at(value, planned) == null)) && ' ' + T('Mit „?“ markierte Werte sind noch nicht bekannt.')}</p>`}
    </div>`;
}
