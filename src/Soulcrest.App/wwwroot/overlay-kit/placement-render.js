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
    // Runs before the changed content is drawn, so that this image covers the whole surface as well.
    const observer = new MutationObserver(records => { inspect(records); cover(); });
    const watch = root => {
        if (watched === root) { inspect(observer.takeRecords()); return; }
        observer.disconnect(); watched = root; touched = true;
        observer.observe(root, { attributes: true, childList: true, characterData: true, subtree: true });
    };
    // Chromium's capturer follows one damaged area. Whenever several animations change which area
    // that is, it drops every frame for 250 ms. A transparent layer over the whole surface keeps
    // the area constant: it changes in every image. It exists only while the content itself is animated.
    // Only 30 images per second reach the overlay (user decision 2026-12-29). Left alone, the animations and this
    // layer run with the monitor's refresh rate, eight times as often at 240 Hz. So endless animations
    // are paused and one timer moves all of them on; their speed and phase stay the same.
    const period = 1000 / 30;
    const driven = new Map();
    let clock = null, timer = 0, shade = 0;
    // Counts on instead of switching between two values: two changes before the same image would cancel each other out.
    const cover = () => { if (clock) clock.style.opacity = String(.5 + (shade = (shade + 1) % 50) / 100); };
    const step = () => {
        const now = performance.now();
        driven.forEach((start, animation) => { animation.currentTime = now - start; });
        cover();
    };
    const followAnimations = () => {
        const present = new Set(document.getAnimations());
        driven.forEach((_, animation) => { if (!present.has(animation)) driven.delete(animation); });
        let animated = driven.size > 0;
        present.forEach(animation => {
            if (animation.playState !== "running") return;
            animated = true;
            if (animation.effect.getTiming().iterations !== Infinity) return;
            driven.set(animation, performance.now() - (animation.currentTime ?? 0));
            animation.pause();
        });
        if (animated && !clock) {
            clock = document.createElement("div");
            clock.style.cssText = "position:fixed;inset:0;z-index:2147483647;pointer-events:none;will-change:opacity;background:linear-gradient(transparent,rgba(0,0,0,.001))";
            document.body.append(clock);
            timer = setInterval(step, period);
        } else if (!animated && clock) { clearInterval(timer); clock.remove(); clock = null; }
        // New values must not wait for the next beat.
        if (clock) step();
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
