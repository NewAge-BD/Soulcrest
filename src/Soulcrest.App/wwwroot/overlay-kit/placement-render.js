(() => {
    "use strict";
    const rootId = "overlay-placement-render-surface";
    let active = null;
    // Regular source updates often repeat identical content. Such a revision keeps the finished
    // surface, so running animations are not interrupted by another mount and text fit.
    let watched = null, touched = true, readyAt = 0;
    const inspect = records => {
        if (records.some(record => record.target !== watched || record.attributeName !== "data-render-token")) touched = true;
    };
    const observer = new MutationObserver(inspect);
    const watch = root => {
        if (watched === root) { inspect(observer.takeRecords()); return; }
        observer.disconnect(); watched = root; touched = true;
        observer.observe(root, { attributes: true, childList: true, characterData: true, subtree: true });
    };
    // Chromium's capturer follows one damaged area. Whenever several animations change which area
    // that is, it drops every frame for 250 ms. A transparent layer over the whole surface keeps
    // the area constant. It exists only while the content itself is animated.
    const clockId = "overlay-frame-clock";
    let clock = null;
    const followAnimations = () => {
        const animated = document.getAnimations().some(animation => animation.id !== clockId && animation.playState === "running");
        if (animated && !clock) {
            clock = document.createElement("div");
            clock.style.cssText = "position:fixed;inset:0;z-index:2147483647;pointer-events:none;background:linear-gradient(transparent,rgba(0,0,0,.001))";
            document.body.append(clock);
            clock.animate([{ opacity: .5 }, { opacity: 1 }], { id: clockId, duration: 1000, iterations: Infinity });
        } else if (!animated && clock) { clock.remove(); clock = null; }
        return animated;
    };
    const frame = () => new Promise(resolve => requestAnimationFrame(resolve));
    const bounded = promise => new Promise((resolve, reject) => {
        const timer = setTimeout(() => reject(new Error("Editor assets did not become ready.")), 6000);
        Promise.resolve(promise).then(value => { clearTimeout(timer); resolve(value); }, error => { clearTimeout(timer); reject(error); });
    });
    window.soulcrestPlacementRender = {
        begin(token) {
            const request = { token, state: "waiting" };
            active = request;
            (async () => {
                const start = performance.now();
                let root;
                while (!(root = document.getElementById(rootId)) || root.dataset.renderToken !== token) {
                    if (active !== request) return;
                    if (performance.now() - start > 6000) throw new Error("Editor surface did not arrive.");
                    await frame();
                }
                watch(root);
                const report = () => {
                    const bounds = root.querySelector(".oe-stage").getBoundingClientRect();
                    Object.assign(request, { state: "ready", density: window.devicePixelRatio,
                        viewportWidth: window.innerWidth, viewportHeight: window.innerHeight, readyAt,
                        animated: followAnimations(),
                        left: bounds.left, top: bounds.top, width: bounds.width, height: bounds.height });
                };
                if (!touched && root.clientWidth === window.innerWidth && root.clientHeight === window.innerHeight) { report(); return; }
                await bounded(document.fonts.ready);
                const images = Array.from(root.querySelectorAll("img"));
                images.forEach(image => { image.loading = "eager"; });
                await bounded(Promise.all(images.map(image => image.decode().catch(() => {}))));
                await bounded((async () => {
                    // A failed AssetImage is replaced by its production Razor fallback over the local bridge.
                    while (Array.from(root.querySelectorAll("img")).some(image => !image.complete || image.naturalWidth === 0)) await frame();
                })());
                if (active !== request) return;
                window.soulcrestOverlayEditor.mount(rootId, null, true);
                await frame(); await frame(); await frame();
                if (active !== request || root.dataset.renderToken !== token) return;
                observer.takeRecords(); touched = false; readyAt = Date.now() / 1000;
                report();
            })().catch(error => { if (active === request) Object.assign(request, { state: "error", error: String(error.message || error) }); });
            return true;
        },
        status(token) { return active?.token === token ? active : null; }
    };
})();
