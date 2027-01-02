const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');

const directory = path.join(__dirname, '../src/Soulcrest.App/wwwroot/css');
function declared(file, selector, property) {
    const css = fs.readFileSync(path.join(directory, file), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '');
    return [...css.matchAll(/([^{}]+)\{([^{}]*)\}/g)]
        .filter(([, selectors]) => selectors.split(',').some(one => one.trim() === selector))
        .flatMap(([, , body]) => body.split(';').map(line => line.split(':').map(part => part.trim())))
        .filter(([name]) => name === property).map(([, value]) => value);
}

// A hidden label is taken out of the flow. Without a positioned parent inside the scrolling page it keeps its place in
// the whole window instead: the window grows a second scrollbar and scrolls the app away (user report 2027-01-02).
for (const [name, file, label, parent] of [
    ['loot tab', 'loot-tracker.css', '.loot-simple .visually-hidden', '.loot-page'],
    ['loot session columns', 'loot-tracker.css', '.loot-cell-label', '.loot-page'],
    ['boss search', 'boss-timers.css', '.boss-timer-sr-only', '.boss-timer-search'],
])
    test(`${name}: hidden labels scroll with their page`, () => {
        assert.ok(declared(file, label, 'position').includes('absolute')); // narrow windows may show it as normal text
        assert.deepEqual(declared(file, parent, 'position'), ['relative']);
    });
