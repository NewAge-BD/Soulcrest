const test = require('node:test');
const assert = require('node:assert/strict');
const path = require('node:path');
const { pathToFileURL } = require('node:url');
const load = () => import(pathToFileURL(path.join(__dirname, '../src/Soulcrest.App/wwwroot/daevanion-board-view.js')).href);

test('a board can be fitted to the width or as a whole', async () => {
    const { fit } = await load();
    assert.equal(fit(1500, 800, 1500, 1500, false), 1);
    assert.equal(fit(1500, 750, 1500, 1500, true), .5);
});

test('zooming keeps the point under the pointer and respects the limits', async () => {
    const { zoomAt } = await load();
    const before = { scale: 1, x: -100, y: -50 };
    const after = zoomAt(before, 2, 300, 200, .5, 3);
    assert.equal(after.scale, 2);
    assert.equal((300 - after.x) / after.scale, 300 - before.x);
    assert.equal((200 - after.y) / after.scale, 200 - before.y);
    assert.equal(zoomAt(before, 100, 0, 0, .5, 3).scale, 3);
    assert.equal(zoomAt(before, .01, 0, 0, .5, 3).scale, .5);
});

test('panning never leaves the board and a smaller board is centered', async () => {
    const { clamp } = await load();
    assert.deepEqual(clamp({ scale: 1, x: 90, y: -5000 }, 1000, 800, 1500, 1500), { scale: 1, x: 0, y: -700 });
    assert.deepEqual(clamp({ scale: .5, x: -400, y: 0 }, 1000, 800, 1500, 1500), { scale: .5, x: 125, y: 25 });
});

test('every board starts fully zoomed out and stays so until the player zooms', async () => {
    const { attach, update } = await load();
    let resized;
    globalThis.ResizeObserver = class { constructor(callback) { resized = callback; } observe() {} disconnect() {} };
    const stage = { style: {} }, handlers = {};
    const element = {
        clientWidth: 1000, clientHeight: 500, dataset: { width: '1000', height: '1000' }, classList: { add() {}, remove() {} },
        querySelector: () => stage, addEventListener: (name, handler) => { handlers[name] = handler; }, removeEventListener() {}
    };
    const scale = () => +/scale\((.+)\)/.exec(stage.style.transform)[1];
    const press = zoom => handlers.click({ target: { closest: () => ({ dataset: { boardZoom: zoom } }) } });
    attach(element);
    assert.equal(scale(), .5);
    element.clientHeight = 800; resized();
    assert.equal(scale(), .8);
    press('in'); assert.equal(scale(), 1);
    element.clientHeight = 600; resized();
    assert.equal(scale(), 1);
    update(element, 'zikel');
    assert.equal(scale(), .6);
});

test('a click on a node is reported, dragging and the buttons are not', async () => {
    const { attach } = await load();
    globalThis.ResizeObserver = class { observe() {} disconnect() {} };
    const stage = { style: {} }, handlers = {}, calls = [];
    const element = {
        clientWidth: 1000, clientHeight: 1000, dataset: { width: '1000', height: '1000' }, classList: { add() {}, remove() {} }, contains: () => true,
        setPointerCapture() {}, querySelector: () => stage, addEventListener: (name, handler) => { handlers[name] = handler; }, removeEventListener() {}
    };
    let node = { dataset: { nodeId: '42' } }, prevented = 0;
    globalThis.document = { elementFromPoint: () => ({ closest: () => node }) };
    const event = (button, x, y, on) => ({ button, pointerId: 1, clientX: x, clientY: y, target: { closest: () => on ?? null }, preventDefault: () => prevented++ });
    const press = (button, x = 0, y = 0, on = null) => {
        handlers.pointerdown(event(button, 100, 100, on));
        handlers.pointerup(event(button, 100 + x, 100 + y, on));
        handlers[button === 2 ? 'contextmenu' : 'click'](event(button, 100 + x, 100 + y, on));
    };
    attach(element, { invokeMethodAsync: (...call) => { calls.push(call); return Promise.resolve(); } });
    press(0); press(2); press(0, 3, 4);
    assert.deepEqual(calls.splice(0), [['EditNode', 42, true], ['EditNode', 42, false], ['EditNode', 42, true]]);
    press(0, 6, 0); press(2, 0, -6);
    press(0, 0, 0, { dataset: { boardZoom: 'in' } }); press(2, 0, 0, { dataset: { boardZoom: 'in' } });
    node = null; press(0); press(2);
    assert.deepEqual(calls, []);
    // The browser menu never opens on a board.
    assert.equal(prevented, 4);
    attach(element); node = { dataset: { nodeId: '42' } }; press(0);
    assert.deepEqual(calls, []);
});
