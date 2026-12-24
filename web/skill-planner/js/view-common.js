import { T, F, L, N, getLanguage } from './i18n.js';
import { html, flag } from './dom.js';
import { costOf } from './skills.js';

export const has = value => value !== undefined && value !== null;
export const ESTIMATED = 'Geschätzt: Mindestens eine Stufe stammt aus einer Community-Tabelle und ist noch nicht im Spiel gemessen.';
export const score = (value, estimated) => (estimated ? '≈ ' : '') + N(value, { signDisplay: 'exceptZero' }).replace('-', '−');
export const skillName = (planner, id) => L(planner.skills.find(s => s.id === id).name);
export const icon = (planner, id) => planner.skills.find(s => s.id === id).icon;
export const points = planner => planner.solution ? Object.values(planner.solution.levels).reduce((sum, level) => sum + costOf(level), 0) : null;
export const number = text => /^-?\d+$/.test(text.trim()) ? +text : null;

export function combatScore(planner, active, level) {
    const [value, estimated, complete] = planner.catalog.scores[active ? 1 : 0].totals[Math.min(level, 41)];
    const hint = F('Alle Stufen über Stufe 1 bis Stufe {0} zusammen. Der Wert von Stufe 1 selbst ist nicht bekannt.', level)
        + (complete ? '' : ' ' + T('Für die obersten Stufen ist noch kein Wert bekannt, sie fehlen in der Summe.')) + (estimated ? ' ' + T(ESTIMATED) : '');
    return html`<small title="${hint}"><img class="cp-icon" src="combat-icons/combat-score.png" alt="">Combat Score <b>${complete ? '' : T('mind.') + ' '}${score(value, estimated)}</b></small>`;
}

/** The planner's messages, shown above every section. */
export function status(planner) {
    const other = planner.suggestion;
    return html`<div class="web-status" aria-live="polite">
        ${planner.problem && html`<div class="sp-alert" role="alert">${T(planner.problem)}
            ${other && html`<button type="button" class="btn" data-act="suggestion">${skillName(planner, other.id)} · ${T(other.label)} · ${other.value < 0 ? T('Fixierung lösen') : 'Lv. ' + other.value}</button>`}</div>`}
        ${planner.checking && html`<small class="web-busy"><i></i>${T('Verteilung wird geprüft …')}</small>`}
    </div>`;
}

/** Points of the cheapest board route for the planned levels. */
export function minimum(planner) {
    const { minimum: state } = planner, budget = planner.boardPlan.points.normal ?? null;
    let result;
    if (!state || state.pending) result = html`<span>${T('Mindestbedarf wird berechnet …')}</span>`;
    else if (state.failed) result = html`<span>${T('Berechnung unvollständig. Bitte erneut versuchen.')}</span><button type="button" class="btn" data-act="minimum">${T('Neu berechnen')}</button>`;
    else if (state.points === null) result = html`<span class="short">${T('Diese Board-Level sind auf den Boards nicht gemeinsam erreichbar.')}</span>`;
    else result = html`<strong class="sp-amount" title="${T('Günstigste gefundene Route. In seltenen Fällen geht es einen Punkt günstiger.')}">${state.refining ? '≤ ' : ''}${F('{0} Punkte', state.points)}</strong>
        <span class="${has(budget) && state.points > budget ? 'short' : ''}">${has(budget)
            ? F('{0} verfügbar', budget) + ' · ' + (state.points > budget ? F('{0} fehlen', state.points - budget) : F('{0} übrig', budget - state.points)) : T('Budget unbekannt')}</span>`;
    return html`<div class="sp-minimum" data-board-minimum role="status">
        <div><strong>Daevanion · ${T('Mindestbedarf')}</strong><small>${T('Geplante Skill-Level mit gemeinsamen Wegen ab Start')}</small></div>
        ${result}
        <button type="button" class="btn" data-act="tab" data-tab="daevanion">${T('Board planen')}</button></div>`;
}
export { T, F, L, N, getLanguage, html, flag };
