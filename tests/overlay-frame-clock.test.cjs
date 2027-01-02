const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const vm = require('node:vm');
const script = fs.readFileSync(path.join(__dirname, '../src/Soulcrest.App/wwwroot/overlay-kit/placement-render.js'), 'utf8');

/** A monitor with 240 Hz: whatever keeps running by itself costs 240 images a second. */
function surface() {
    const state = { now: 1000, animations: [], layers: [], timers: new Map(), nextTimer: 0, revision: 0, mounts: 0 };
    const root = {
        dataset: {}, clientWidth: 360, clientHeight: 440, querySelectorAll: () => [],
        querySelector: () => ({ getBoundingClientRect: () => ({ left: 0, top: 0, width: 360, height: 440 }) })
    };
    const document = {
        fonts: { ready: Promise.resolve() }, getElementById: () => root, getAnimations: () => state.animations.slice(),
        createElement: () => ({ style: {}, remove() { state.layers = state.layers.filter(layer => layer !== this); }, animate() { throw new Error('The layer must not run by itself.'); } }),
        body: { append: layer => state.layers.push(layer) }
    };
    const window = { innerWidth: 360, innerHeight: 440, devicePixelRatio: 1, soulcrestOverlayEditor: { mount() { state.mounts++; } } };
    let records = [];
    vm.runInNewContext(script, {
        window, document, Date, console, Promise, setTimeout, clearTimeout,
        performance: { now: () => state.now }, requestAnimationFrame: callback => setImmediate(callback),
        MutationObserver: class { constructor(callback) { state.mutate = () => callback([{ target: {}, attributeName: 'class' }]); } observe() {} disconnect() {} takeRecords() { const taken = records; records = []; return taken; } },
        setInterval(callback, period) { state.timers.set(++state.nextTimer, { callback, period, due: state.now + period }); return state.nextTimer; },
        clearInterval(id) { state.timers.delete(id); }
    });
    return Object.assign(state, {
        animation({ iterations = Infinity, playState = 'running', currentTime = 0 } = {}) {
            const animation = {
                playState, moves: 0, at: currentTime, effect: { getTiming: () => ({ iterations }) },
                get currentTime() { return this.at; }, set currentTime(value) { this.at = value; this.moves++; }, pause() { this.playState = 'paused'; }
            };
            state.animations.push(animation);
            return animation;
        },
        async show(changed = true) {
            if (changed) records.push({ target: {}, attributeName: 'class' });
            const token = root.dataset.renderToken = String(++state.revision);
            window.soulcrestPlacementRender.begin(token);
            for (let turn = 0; turn < 50; turn++) {
                await new Promise(resolve => setImmediate(resolve));
                const status = window.soulcrestPlacementRender.status(token);
                if (status.state === 'error') throw new Error(status.error);
                if (status.state === 'ready') return status;
            }
            throw new Error('The surface did not become ready.');
        },
        wait(milliseconds) {
            for (const end = state.now + milliseconds; ;) {
                const next = [...state.timers.values()].sort((a, b) => a.due - b.due)[0];
                if (!next || next.due > end) { state.now = end; return; }
                state.now = next.due; next.due += next.period; next.callback();
            }
        }
    });
}

test('endless animations move 30 times a second at their own speed', async () => {
    const view = surface(), ribbon = view.animation({ currentTime: 250 }), pulse = view.animation();
    assert.equal((await view.show()).animated, true);
    assert.deepEqual([ribbon.playState, pulse.playState], ['paused', 'paused'], 'nothing may follow the refresh rate of the monitor');
    assert.equal(view.timers.size, 1);
    ribbon.moves = 0;
    let changes = 0, last = view.layers[0].style.opacity;
    for (let step = 0; step < 1000; step++) { view.wait(1); if (view.layers[0].style.opacity !== last) { changes++; last = view.layers[0].style.opacity; } }
    assert.ok(ribbon.moves >= 29 && ribbon.moves <= 30, `${ribbon.moves} images`);
    assert.equal(changes, ribbon.moves, 'every image covers the whole surface');
    assert.ok(Math.abs(ribbon.currentTime - 1250) < 34 && Math.abs(pulse.currentTime - 1000) < 34);
});

test('a new value is shown at once and does not disturb running animations', async () => {
    const view = surface(), ribbon = view.animation();
    await view.show();
    view.wait(510);
    const moves = ribbon.moves, mounts = view.mounts, added = view.animation();
    await view.show(false);
    assert.equal(ribbon.moves, moves + 1);
    assert.ok(Math.abs(ribbon.currentTime - 510) < .001);
    assert.equal(added.playState, 'paused');
    assert.deepEqual([view.timers.size, view.layers.length, view.mounts], [1, 1, mounts]);
});

test('changed content never draws only a part of the surface', async () => {
    const view = surface(); view.animation();
    await view.show();
    for (const changes of [1, 2, 3]) {
        const before = view.layers[0].style.opacity;
        for (let change = 0; change < changes; change++) view.mutate();
        assert.notEqual(view.layers[0].style.opacity, before, `${changes} changes before one image`);
    }
    view.animations = [];
    await view.show();
    view.mutate(); // without animations there is no layer to keep up
    assert.equal(view.layers.length, 0);
});

test('a surface without moving content has neither a timer nor a layer', async () => {
    const view = surface(), stopped = view.animation({ playState: 'paused', currentTime: 70 });
    assert.equal((await view.show()).animated, false);
    view.wait(1000);
    assert.deepEqual([view.timers.size, view.layers.length, stopped.moves], [0, 0, 0]);
    view.animation();
    assert.equal((await view.show()).animated, true);
    view.animations = [stopped]; // animations switched off or the item is gone
    assert.equal((await view.show()).animated, false);
    assert.deepEqual([view.timers.size, view.layers.length, stopped.moves], [0, 0, 0]);
});

test('a short effect with an end still runs by itself and finishes', async () => {
    const view = surface(), flash = view.animation({ iterations: 1 });
    assert.equal((await view.show()).animated, true);
    view.wait(200);
    assert.deepEqual([flash.playState, flash.moves, view.timers.size], ['running', 0, 1]);
});
