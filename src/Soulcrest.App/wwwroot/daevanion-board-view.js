// Pan with the held left button, zoom with the wheel. A click on a node is reported to its owner; dragging never is.
const views = new WeakMap();

export function fit(width, height, naturalWidth, naturalHeight, whole) {
    const full = width / naturalWidth;
    return whole ? Math.min(full, height / naturalHeight) : full;
}

// Keeps the point under the pointer in place.
export function zoomAt(view, factor, x, y, min, max) {
    const scale = Math.min(max, Math.max(min, view.scale * factor));
    const ratio = scale / view.scale;
    return { scale, x: x - (x - view.x) * ratio, y: y - (y - view.y) * ratio };
}

// Centers a board smaller than the window and otherwise never leaves empty space beside it.
export function clamp(view, width, height, naturalWidth, naturalHeight) {
    const axis = (offset, outer, inner) => inner <= outer ? (outer - inner) / 2 : Math.min(0, Math.max(outer - inner, offset));
    return { scale: view.scale, x: axis(view.x, width, naturalWidth * view.scale), y: axis(view.y, height, naturalHeight * view.scale) };
}

/** Two points of one press that still count as a click. */
export const still = (from, to) => Math.hypot(to.clientX - from.x, to.clientY - from.y) <= 5;

export function attach(element, owner) {
    detach(element);
    const size = () => [element.clientWidth, element.clientHeight, +element.dataset.width, +element.dataset.height];
    const state = { view: null, drag: null, press: null, width: 0, key: "", whole: true };
    const show = view => {
        const [w, h, nw, nh] = size();
        const stage = element.querySelector('[data-board-stage]');
        if (!stage || !w || !nw) return;
        state.view = clamp(view, w, h, nw, nh);
        stage.style.transform = `translate(${state.view.x}px,${state.view.y}px) scale(${state.view.scale})`;
    };
    const reset = whole => {
        const [w, h, nw, nh] = size();
        if (!w || !nw) return;
        const scale = fit(w, h, nw, nh, whole);
        state.width = w;
        state.whole = whole;
        show({ scale, x: 0, y: (h - nh * scale) / 2 });
    };
    const zoom = (factor, x, y) => {
        const [w, h, nw, nh] = size();
        if (!state.view) return;
        const min = fit(w, h, nw, nh, true);
        show(zoomAt(state.view, factor, x ?? w / 2, y ?? h / 2, min, Math.max(2.5, min * 6)));
        state.whole = state.view.scale <= min;
    };
    const edit = (event, add) => {
        const press = state.press;
        state.press = null;
        if (!owner || !press || !still(press, event)) return;
        // The pointer is captured by the viewer, so the node is looked up by its place.
        const node = document.elementFromPoint(event.clientX, event.clientY)?.closest('[data-node-id]');
        if (node && element.contains(node)) owner.invokeMethodAsync('EditNode', +node.dataset.nodeId, add).catch(() => { });
    };
    const handlers = {
        wheel: event => {
            event.preventDefault();
            const box = element.getBoundingClientRect();
            const pixels = event.deltaMode === 1 ? event.deltaY * 33 : event.deltaY;
            zoom(Math.exp(-pixels * .0015), event.clientX - box.left, event.clientY - box.top);
        },
        pointerdown: event => {
            state.press = event.target.closest('button') ? null : { x: event.clientX, y: event.clientY };
            if (event.button !== 0 || !state.view || event.target.closest('button')) return;
            state.drag = { id: event.pointerId, x: event.clientX - state.view.x, y: event.clientY - state.view.y };
            element.setPointerCapture(event.pointerId);
            element.classList.add('dragging');
        },
        pointermove: event => {
            if (state.drag?.id === event.pointerId)
                show({ scale: state.view.scale, x: event.clientX - state.drag.x, y: event.clientY - state.drag.y });
        },
        pointerup: () => { state.drag = null; element.classList.remove('dragging'); },
        pointercancel: () => { state.drag = null; element.classList.remove('dragging'); },
        dragstart: event => event.preventDefault(),
        keydown: event => {
            const step = { ArrowLeft: [80, 0], ArrowRight: [-80, 0], ArrowUp: [0, 80], ArrowDown: [0, -80] }[event.key];
            if (step && state.view) show({ scale: state.view.scale, x: state.view.x + step[0], y: state.view.y + step[1] });
            else if (event.key === '+') zoom(1.25);
            else if (event.key === '-') zoom(.8);
            else return;
            event.preventDefault();
        },
        click: event => {
            const action = event.target.closest('[data-board-zoom]')?.dataset.boardZoom;
            if (!action) return edit(event, true);
            if (action === 'in') zoom(1.25);
            else if (action === 'out') zoom(.8);
            else reset(action === 'whole');
        },
        contextmenu: event => {
            event.preventDefault();
            edit(event, false);
        }
    };
    for (const [name, handler] of Object.entries(handlers)) element.addEventListener(name, handler, { passive: false });
    const observer = new ResizeObserver(() => {
        const [w, , nw] = size();
        // Until the player zooms in, the whole board stays visible at every size.
        if (!state.view || !state.width || state.whole) { reset(true); return; }
        if (w && w !== state.width) {
            const ratio = w / state.width;
            state.width = w;
            show({ scale: state.view.scale * ratio, x: state.view.x * ratio, y: state.view.y * ratio });
        } else if (nw) show(state.view);
    });
    observer.observe(element);
    views.set(element, { handlers, observer, reset, state });
    reset(true);
}

// Another board starts fully zoomed out again; a new route on the same board keeps the view.
export function update(element, key) {
    const view = views.get(element);
    if (!view) return;
    if (view.state.key !== key) { view.state.key = key; view.reset(true); }
}

export function detach(element) {
    const view = views.get(element);
    if (!view) return;
    for (const [name, handler] of Object.entries(view.handlers)) element.removeEventListener(name, handler);
    view.observer.disconnect();
    views.delete(element);
}
