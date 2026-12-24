// Writes generated markup into the page and only touches what changed, so focus, open lists and typed text survive.
const ESCAPES = { '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' };
export const esc = value => String(value).replace(/[&<>"']/g, c => ESCAPES[c]);
class Markup { constructor(text) { this.text = text; } }
const text = value => value === null || value === undefined || value === false || value === true ? ''
    : value instanceof Markup ? value.text : Array.isArray(value) ? value.map(text).join('') : esc(value);
/** Tagged template; every inserted value is escaped unless it is markup itself. Only attributes such as aria-pressed show true and false. */
export const html = (parts, ...values) => new Markup(parts.reduce((all, part, i) => {
    const value = values[i - 1];
    return all + (typeof value === 'boolean' && parts[i - 1].endsWith('="') ? String(value) : text(value)) + part;
}));
/** Attribute without a value, e.g. ${flag('disabled', busy)}. */
export const flag = (name, on) => on ? new Markup(name) : '';

export function render(element, markup) {
    const template = document.createElement('template');
    template.innerHTML = markup.text;
    children(element, template.content);
}

const keyOf = node => node.nodeType === 1 ? node.dataset.key ?? (node.id || null) : null;

function children(parent, wanted) {
    const keyed = new Map();
    for (const node of parent.childNodes) { const key = keyOf(node); if (key !== null) keyed.set(key, node); }
    let at = parent.firstChild;
    for (const next of [...wanted.childNodes]) {
        const key = keyOf(next);
        let found = key !== null ? keyed.get(key) : at && keyOf(at) === null ? at : null;
        if (found && (found.nodeName !== next.nodeName || found.parentNode !== parent)) found = null;
        if (!found) { parent.insertBefore(next, at); settle(next); continue; }
        if (found === at) at = at.nextSibling; else parent.insertBefore(found, at);
        patch(found, next);
    }
    while (at) { const after = at.nextSibling; at.remove(); at = after; }
}

function patch(node, next) {
    if (node.nodeType !== 1) { if (node.nodeValue !== next.nodeValue) node.nodeValue = next.nodeValue; return; }
    // Attributes named here belong to the browser or to another script.
    const own = (node.dataset.own ?? '').split(' ');
    for (const { name } of [...node.attributes]) if (!next.hasAttribute(name) && !own.includes(name)) node.removeAttribute(name);
    for (const { name, value } of next.attributes) if (!own.includes(name) && node.getAttribute(name) !== value) node.setAttribute(name, value);
    children(node, next);
    if (node.matches('select,input')) settle(node);
}

function settle(node) {
    if (node.nodeType !== 1) return;
    if (node.matches('select')) choose(node);
    else if (node.matches('input')) state(node);
    else for (const field of node.querySelectorAll('select,input')) field.matches('select') ? choose(field) : state(field);
}
function choose(select) {
    const value = select.dataset.value ?? '';
    if (select.value !== value) select.value = value;
}
function state(input) {
    if (input.type === 'checkbox') input.checked = input.hasAttribute('checked');
    else if (!input.typing && input.value !== (input.getAttribute('value') ?? '')) input.value = input.getAttribute('value') ?? '';
}

/** Entries stay untouched while they are typed; afterwards the plan's value is shown again, also when an entry was rejected. */
export function watchTyping(root) {
    root.addEventListener('input', ({ target }) => { if (target.matches('input:not([type=checkbox])')) target.typing = true; }, true);
    for (const name of ['change', 'focusout']) root.addEventListener(name, ({ target }) => { target.typing = false; }, true);
}
