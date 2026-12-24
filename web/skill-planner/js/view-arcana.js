import { T, F, L, html, flag, has, status, skillName, icon } from './view-common.js';

const EFFECTS = {
    vigor: [[2, '+60 PvE-Angriff ab 70 % LP'], [4, '+150 PvE-Angriff ab 70 % LP']],
    magic: [[2, 'Bei höchstens 20 % MP erhältst du 1.500 MP zurück (30 s Abklingzeit).'], [4, '+1.000 PvE-Verteidigung ab 50 % MP']],
    punishment: [[2, '+5 % PvE-Schadensresistenz'], [4, 'Ab 70 % LP erhältst du +100 PvE-Angriff und +5 % Bossschaden.']],
    protection: [[2, '+5 % Wiederherstellung'], [4, '+10 % Statuseffektresistenz. Bei höchstens 30 % LP absorbiert ein Schild 5 s lang bis zu 10.000 Schaden (120 s Abklingzeit).']],
    indomitability: [[2, '+5 % PvP-Schadensresistenz'], [4, '+1.000 kritische Trefferresistenz. Bei Betäubung, Niederschlag, Hochschleudern, Griff, Frost oder Furcht erhältst du 5 s lang +50 % PvP-Schadensresistenz (150 s Abklingzeit).']]
};
const SYMBOLS = [
    'M5 3H19Q19 14 12 14Q5 14 5 3ZM12 14V21M7 21H17M6 7H18',
    'M5 3H19Q22 3 21 7H17M5 3Q8 3 7 11L6 17M19 3Q16 3 17 18Q17 21 14 21H5Q2 21 3 17H17M10 8H14M10 12H13',
    'M12 2A10 10 0 1 0 12 22A10 10 0 1 0 12 2ZM17 7L14 14L7 17L10 10ZM10 10L14 14',
    'M3 18Q6 16 6 10A6 6 0 0 1 18 10Q18 16 21 18ZM10 21H14M12 4V2',
    'M12 2A7 8 0 1 0 12 18A7 8 0 1 0 12 2ZM12 18V22M9 22H15M9 10L13 6M11 13L15 9',
    'M12 2V21M7 21H17M3 6H21M5 6L1 15Q5 20 9 15ZM15 15L19 6L23 15Q19 20 15 15ZM1 15H9M15 15H23'
];
export const chosenSet = (planner, card) => card.sets.find(s => s.id === planner.plan.sets[card.id]) ?? card.sets[0];

export function arcanaView(planner, error) {
    const { catalog, solution, goals } = planner, sets = Map.groupBy(catalog.cards.map(card => chosenSet(planner, card)), set => set.id);
    return html`<section class="arc" data-arcana-calculator>
        <header><h2><img src="combat-icons/arcana.svg" alt=""> Arcana Calculator</h2>
            <button type="button" ${flag('disabled', planner.checking || !Object.values(planner.build.skills).some(pin => has(pin.arcana)))} data-act="clear-arcana">${T('Wünsche zurücksetzen')}</button></header>
        ${status(planner)}
        ${[true, false].map(active => html`<div class="arc-title"><h3>${T(active ? 'Aktive Skills' : 'Passive Skills')}</h3>${active && html`<small>${T('Leer = automatisch · 0 = ausgeschlossen')}</small>`}</div>
            <div class="arc-skills">${planner.skills.filter(s => s.active === active).map(skill => wish(planner, skill, goals[skill.id] ?? -1, error))}</div>`)}
        <div class="arc-title"><h3>${T('Kartenverteilung')}</h3><small><b>◆ ${T('Wunschlevel')}</b> · ${T('Automatisch ergänzt')}</small></div>
        <div class="arc-cards">${catalog.cards.map((card, i) => {
            const set = chosenSet(planner, card), name = card.id === 'Compass' ? T('Kompass') : card.id;
            return html`<article data-key="${card.id}" data-arcana-card="${card.id}" style="background-image:var(--shade),url('${set.image}')">
                <h4><svg viewBox="0 0 24 24" aria-hidden="true"><path d="${SYMBOLS[i]}"></path></svg> ${name} <em>+5</em></h4>
                <select aria-label="${name} · Set" data-value="${set.id}" data-change="set" data-card="${card.id}">${card.sets.map(s => html`<option value="${s.id}">${s.name}</option>`)}</select>
                <p class="arc-god">${set.stats.map(stat => html`<span>${L(catalog.cardStats[stat])} <b>${set.points}</b></span>`)}</p>
                ${solution?.cards[i].map(({ id, level }) => html`<div class="${has(goals[id]) ? 'target' : ''}"><img src="${icon(planner, id)}" alt=""><span>${skillName(planner, id)}</span><strong>${has(goals[id]) ? '◆ ' : ''}+${level}</strong></div>`)}
            </article>`;
        })}</div>
        <div class="arc-title"><h3>${T('Set-Effekte')}</h3></div>
        <div class="arc-sets" aria-live="polite">${[...sets].sort((a, b) => b[1].length - a[1].length).map(([id, cards]) => html`<article data-key="set-${id}" data-arcana-set="${id}">
            <h4>${cards[0].name} <em>${cards.length === 1 ? T('1 Karte') : F('{0} Karten', cards.length)}</em></h4>
            ${EFFECTS[id].map(([threshold, effect]) => {
                const open = cards.length >= threshold, state = T(open ? 'Freigeschaltet' : 'Nicht freigeschaltet');
                return html`<p class="${open ? 'unlocked' : 'locked'}"><b aria-label="${F('Ab {0} Karten', threshold)} · ${state}" title="${state}">${threshold}</b><span>${T(effect)}</span>${open && html`<strong aria-hidden="true">✓</strong>`}</p>`;
            })}</article>`)}</div>
    </section>`;
}

function wish(planner, { id, name, icon: image }, goal, error) {
    const allowed = planner.allowed?.[id] ?? [], max = planner.arcanaMaximum(id), label = L(name);
    const hint = planner.hasTargets ? T('Max.') + ' ' + (max ?? '…') : T('Zulässige Level') + ' · ' + allowed.join(', ');
    const down = goal >= 0 ? goal - 1 : 0, up = goal >= 0 ? goal + 1 : 1;
    return html`<article data-key="a${id}" data-arcana-skill="${id}" class="${goal === 0 ? 'excluded' : goal > 0 ? 'target' : ''}">
        <img src="${image}" alt=""><strong>${label}</strong>
        <div class="arc-step"><button type="button" aria-label="${T('Level senken')} · ${label}" ${flag('disabled', !allowed.includes(down))} data-act="arcana" data-id="${id}" data-level="${down}">−</button>
            <input id="arcana-${id}" type="text" inputmode="numeric" placeholder="${has(planner.pin(id).target) ? '0' : '·'}" title="${hint}" aria-label="${T('Wunschlevel')} · ${label}" value="${goal < 0 ? '' : goal}" data-change="arcana" data-skill="${id}">
            <button type="button" aria-label="${T('Level erhöhen')} · ${label}" ${flag('disabled', !allowed.includes(up) || has(max) && up > max)} data-act="arcana" data-id="${id}" data-level="${up}">+</button></div>
        <small title="${hint}">${T('Max.')} ${max ?? '…'}${has(max) && html` <b title="${T('Noch verfügbar')}"><span>${T('Noch verfügbar')} </span>+${max - Math.max(0, goal)}</b>`}</small>
        ${error === id && html`<small role="alert">${T('Nicht erreichbares Level')} · ${hint}</small>`}
    </article>`;
}
