const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');

const directory = path.join(__dirname, '../src/Soulcrest.App/wwwroot/overlay-kit');
const read = name => fs.readFileSync(path.join(directory, name), 'utf8');
function groupedRules(css, media = []) {
    css = css.replace(/\/\*[\s\S]*?\*\//g, '');
    const result = [];
    let position = 0;
    while (position < css.length) {
        const opening = css.indexOf('{', position);
        if (opening < 0) break;
        const selector = css.slice(position, opening).trim();
        let ending = opening + 1, depth = 1, quote = null;
        for (; ending < css.length && depth; ending++) {
            const character = css[ending];
            if (quote) {
                if (character === '\\') ending++;
                else if (character === quote) quote = null;
            } else if (character === '"' || character === "'") quote = character;
            else if (character === '{') depth++;
            else if (character === '}') depth--;
        }
        const content = css.slice(opening + 1, ending - 1);
        if (selector.startsWith('@media') || selector.startsWith('@container')) result.push(...groupedRules(content, [...media, selector]));
        else result.push({ selector, media, declarations: content.replace(/\s+/g, ' ').trim() });
        position = ending;
    }
    return result;
}

test('the editor page foundation keeps the host page free to size and scroll', () => {
    const foundation = groupedRules(read('base.css')).filter(rule => rule.selector === '.overlay-editor.page');
    assert.ok(foundation.length > 0);
    for (const rule of foundation)
        assert.doesNotMatch(rule.declarations, /\b(?:height|overflow(?:-[xy])?)\s*:/);
});

for (const name of ['base.css', 'overlay-editor.css', 'overlay-widgets.css', 'browser-preview.css', 'overlay-display.css']) {
    test(`${name} cannot select application content outside its editor boundary`, () => {
        const css = read(name);
        const rules = groupedRules(css);
        assert.ok(rules.length > 0);
        for (const rule of rules) {
            if (rule.selector.startsWith('@keyframes ')) {
                assert.match(rule.selector, /^@keyframes oe-(?:rarity|daily|abyss)-[a-z-]+$/);
                continue; // Keyframe steps animate paint; they do not select DOM content.
            }
            // Commas inside :has() and :not() belong to a selector, not a new boundary.
            const selectors = rule.selector.split(/,(?![^()]*\))/);
            for (const selector of selectors)
                assert.match(selector.trim(), /\.overlay-editor\b/, selector);
        }
        assert.doesNotMatch(css, /url\s*\(/i);
        assert.doesNotMatch(css, /(?:^|[{},])\s*(?:html|body|:root|#app)\s*(?:[,{])/m);
    });
}

test('neutral metric typography includes labels, icons, tones and fit hints', () => {
    const css = read('overlay-widgets.css');
    for (const selector of ['.overlay-widget-viewport', '.overlay-widget-label', '.overlay-widget-value',
        '.overlay-widget-detail', '.overlay-value-text', '.metric-tone-muted', '.metric-tone-positive', '.metric-tone-accent'])
        assert.ok(css.includes(selector), selector);
    assert.match(css, /font-size: calc\(22px \* var\(--widget-font-scale, 1\) \* var\(--line-fit, 1\)\)/);
    assert.doesNotMatch(css, /overlay-widget-(?:silver|trash|spot|loot-scroll|grind-rating|controls)/);
});

test('native dialog styling keeps its own boundary and does not inherit the editor page inset', () => {
    const css = read('base.css') + read('overlay-editor.css') + read('browser-preview.css');
    assert.match(css, /\.overlay-editor\.modal::backdrop/);
    assert.match(css, /\.overlay-editor\.browser-overlay-dialog::backdrop/);
    assert.match(css, /\.overlay-editor:not\(dialog\):not\(\.oe-drag-ghost\)\{padding-top:22px\}/);
    assert.doesNotMatch(css, /\.overlay-editor\{height:100%;margin:0;overflow:hidden\}/);
    assert.doesNotMatch(css, /background-scene|spot-backgrounds/);
});

test('isolated dialog helper leaves the existing Soulcrest application API untouched', () => {
    const existing = { marker: 'existing application' };
    const window = { soulcrest: existing };
    vm.runInNewContext(read('dialogs.js'), { window, document: {} });
    assert.equal(window.soulcrest, existing);
    assert.deepEqual(Object.keys(window.soulcrestOverlayDialogs), ['showDialog', 'closeDialog']);
});
