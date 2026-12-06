"use strict";

// The detective's cursor: a brass magnifying glass whose lens centre is the pointer. Over evidence it
// grows to inspect; over anything clickable it becomes a red pushpin. Text fields keep the normal caret.
// Desktop pointers only, and never when the visitor asked for reduced motion.
(() => {
    if (!matchMedia("(pointer: fine) and (hover: hover) and (prefers-reduced-motion: no-preference)").matches) return;

    const interactive = "a, button, [role='button'], label, select, summary, .lineup [data-lamp]";
    const inspectable = ".landing-step, .landing-quote__art, .landing-watch, .landing-hero__scene, .lineup";
    const typing = "input:not([type='checkbox']):not([type='radio']):not([type='submit']):not([type='button']), textarea, [contenteditable='true']";

    const cursor = document.createElement("div");
    cursor.className = "site-cursor";
    cursor.setAttribute("aria-hidden", "true");
    cursor.innerHTML =
        '<span class="site-cursor__glass"><span class="site-cursor__lens"></span>' +
        '<img src="/img/cursor-magnifier.webp" alt="" width="176" height="128"></span>' +
        '<img class="site-cursor__pin" src="/img/cursor-pin.webp" alt="" width="96" height="137">';
    document.body.append(cursor);

    const root = document.documentElement;
    root.classList.add("site-cursor-on");

    let x = -100, y = -100, frame = 0;
    const place = () => {
        frame = 0;
        cursor.style.transform = `translate3d(${x}px, ${y}px, 0)`;
    };
    addEventListener("pointermove", event => {
        if (event.pointerType !== "mouse") return;
        x = event.clientX;
        y = event.clientY;
        root.classList.add("site-cursor-shown");
        const target = event.target instanceof Element ? event.target : null;
        const mode = target?.closest(typing) ? "text"
            : target?.closest(interactive) ? "link"
            : target?.closest(inspectable) ? "lens" : "";
        if (cursor.dataset.mode !== mode) cursor.dataset.mode = mode;
        frame ||= requestAnimationFrame(place);
    }, { passive: true });

    const hide = () => root.classList.remove("site-cursor-shown");
    document.addEventListener("pointerleave", hide);
    addEventListener("blur", hide);
    addEventListener("pointerdown", () => cursor.classList.add("is-pressed"));
    addEventListener("pointerup", () => cursor.classList.remove("is-pressed"));
})();
