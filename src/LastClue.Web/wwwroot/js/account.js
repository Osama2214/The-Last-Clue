"use strict";

// The line-up beside the sign-in and register forms. Suspects follow the caret while a name or
// email is typed, turn away from a password (one peeks when it is shown), grow suspicious at an
// error and put their hands up on success. When nothing is happening they blink and watch the pointer.
(() => {
    const lineup = document.querySelector("[data-lineup]");
    const form = document.querySelector("[data-auth-form]");
    if (!lineup || !form) return;

    const reduced = matchMedia("(prefers-reduced-motion: reduce)").matches;
    const password = form.querySelector('input[name="password"]');
    const toggle = form.querySelector("[data-password-toggle]");
    let mood = "idle";
    let settle = 0;

    const setMood = next => {
        clearTimeout(settle);
        if (next === "suspicious" && mood === "suspicious") {
            // Replay the shake on a second error.
            lineup.dataset.mood = "idle";
            void lineup.getBoundingClientRect();
        }
        mood = next;
        lineup.dataset.mood = next;
        if (next === "suspicious" && lamp.hold === null) knock = 1.4;
        stopSneak();
        clearTimeout(peekTimer);
        if (next === "peek") peekLoop();
    };

    // While a hidden password is typed, now and then one suspect opens their eyes and tries to
    // sneak a look at it, leaning in a touch, then shuts them again.
    let sneakTimer = 0, sneakRest = 0, lastSneak = 0, peekTimer = 0;
    const stopSneak = () => { clearTimeout(sneakTimer); delete lineup.dataset.sneak; };
    const sneak = ms => {
        let n;
        do n = 1 + Math.floor(Math.random() * 4); while (n === lastSneak);
        lastSneak = n;
        lineup.dataset.sneak = String(n);
        sneakTimer = setTimeout(() => { stopSneak(); sneakRest = performance.now() + 500; }, ms);
    };
    // The password is shown: every so often one of them steals a look, holds it a moment, then shuts it again.
    const peekLoop = () => {
        peekTimer = setTimeout(() => {
            if (mood !== "peek") return;
            sneak(1000 + Math.random() * 500);
            peekLoop();
        }, 1600 + Math.random() * 1400);
    };
    const maybeSneak = () => {
        const now = performance.now();
        if (lineup.dataset.sneak || now < sneakRest || Math.random() > 0.45) return;
        sneak(1800 + Math.random() * 900);
    };

    // The lamp swings like a real pendulum: always the same beat, a gentle sway at rest. An error
    // knocks it hard, and the swing (and with it its speed) dies away gradually. It can also be
    // held at an angle (grabbed with the pointer, or turned on a suspect) and let go from there.
    let knock = 0;
    const lamp = { hold: null, ease: 0.1, angle: 0, release: () => {} };
    if (!reduced) {
        lineup.classList.add("is-pendulum");
        const period = 6.8, rest = 1, settleTime = 2.4, pickUp = 0.35, omega = 2 * Math.PI / period;
        let extra = 0, phase = 0, angle = 0, speed = 0, last = performance.now(), drawn = 0;
        // Only the few things that follow the lamp are moved, each frame. (Setting --swing on the
        // svg made the browser restyle every element in the scene each frame, and the memory that
        // churned through piled up into gigabytes before it was given back.)
        const hanging = lineup.querySelector(".lineup__lamp");
        const dark = lineup.querySelector(".lineup__dark");
        const pool = lineup.querySelector(".lamp__pool");
        const shadows = [...lineup.querySelectorAll(".lineup__cast > .suspect")].map(suspect => ({
            cx: parseFloat(suspect.style.getPropertyValue("--cx")),
            floor: suspect.querySelector(".suspect__floor"),
            walls: suspect.querySelectorAll(".suspect__wall"),
        }));
        const draw = beam => {
            hanging.style.rotate = `${(beam * 3.2).toFixed(3)}deg`;
            dark.style.translate = `${(beam * -42).toFixed(2)}px 0`;
            pool.style.translate = `${(beam * -52).toFixed(2)}px 0`;
            for (const { cx, floor, walls } of shadows) {
                const off = cx - 222 + 52 * beam;
                floor.style.translate = `${(off * 0.22).toFixed(2)}px 1px`;
                floor.style.scale = `${(1.1 + 0.002 * Math.abs(off)).toFixed(4)} 1`;
                const wall = `${((cx - 222 + 30 * beam) * 0.09).toFixed(2)}px 7px`;
                for (const w of walls) w.style.translate = wall;
            }
        };
        const swing = now => {
            const dt = Math.max(0.001, Math.min(0.1, (now - last) / 1000));
            last = now;
            if (lamp.hold !== null) {
                const before = angle;
                angle += (lamp.hold - angle) * (1 - Math.exp(-dt / lamp.ease));
                speed = speed * 0.6 + ((angle - before) / dt) * 0.4;
            } else {
                phase += omega * dt;
                knock *= Math.exp(-dt / settleTime);                       // the push fades away...
                extra += (knock - extra) * (1 - Math.exp(-dt / pickUp));   // ...and the swing follows it smoothly
                angle = (rest + extra) * Math.sin(phase);
            }
            lamp.angle = angle;
            // 60 frames a second is plenty for a slow swing, also on faster screens.
            if (now - drawn > 15) { drawn = now; draw(angle); }
            frame = visible ? requestAnimationFrame(swing) : 0;
        };
        // Let go: it swings on from where it is, as fast as it was moving, and settles back down.
        lamp.release = () => {
            if (lamp.hold === null) return;
            lamp.hold = null;
            // A hard fling still swings no wider than the lamp can be pushed (5 = 16 degrees).
            const most = 5;
            let v = speed / omega;
            if (Math.hypot(angle, v) > most) v = Math.sign(v) * Math.sqrt(Math.max(0, most * most - angle * angle));
            phase = Math.atan2(angle, v);
            knock = extra = Math.hypot(angle, v) - rest;
        };
        // Only while the line-up is on screen (it is hidden on small screens, and may be scrolled away).
        let visible = true, frame = 0;
        new IntersectionObserver(([entry]) => {
            visible = entry.isIntersecting;
            if (visible && !frame) { last = performance.now(); frame = requestAnimationFrame(swing); }
        }).observe(lineup);
        frame = requestAnimationFrame(swing);
    }

    // Where the eyes look. Every change restyles the whole scene, so it only changes in steps of 0.05.
    let lookX = "", lookY = "";
    const look = (x, y) => {
        const nx = (Math.round(Math.max(-1, Math.min(1, x)) * 20) / 20).toFixed(2);
        const ny = (Math.round(Math.max(-1, Math.min(1, y)) * 20) / 20).toFixed(2);
        if (nx !== lookX) lineup.style.setProperty("--lx", lookX = nx);
        if (ny !== lookY) lineup.style.setProperty("--ly", lookY = ny);
    };

    // Point the eyes at a spot on the page, relative to the middle of the line-up.
    const lookAt = (px, py) => {
        const box = lineup.getBoundingClientRect();
        const cx = box.left + box.width / 2;
        const cy = box.top + box.height * 0.45;
        look((px - cx) / (box.width * 0.6), (py - cy) / (box.height * 0.6));
    };

    // Where the caret sits inside a text field, measured with the field's own font.
    const measure = document.createElement("canvas").getContext("2d");
    const caretPoint = input => {
        const box = input.getBoundingClientRect();
        const style = getComputedStyle(input);
        measure.font = `${style.fontWeight} ${style.fontSize} ${style.fontFamily}`;
        const before = input.value.slice(0, input.selectionEnd ?? input.value.length);
        const width = measure.measureText(input.type === "password" ? "•".repeat(before.length) : before).width;
        const pad = parseFloat(style.paddingInlineStart) || 0;
        const rtl = style.direction === "rtl";
        const offset = Math.min(box.width - pad, pad + width - input.scrollLeft);
        return { x: rtl ? box.right - offset : box.left + offset, y: box.top + box.height / 2 };
    };

    const followCaret = input => {
        const point = caretPoint(input);
        lookAt(point.x, point.y);
    };

    const isPassword = input => input === password;
    const shown = () => password?.type === "text";

    const onFocus = input => {
        if (isPassword(input)) {
            setMood(shown() ? "peek" : "hide");
        } else {
            setMood("watch");
            followCaret(input);
        }
    };

    for (const input of form.querySelectorAll("input")) {
        input.addEventListener("focus", () => onFocus(input));
        input.addEventListener("input", () => {
            input.removeAttribute("aria-invalid");
            const error = form.querySelector(`[data-field-error="${input.name}"]`);
            if (error) error.textContent = "";
            if (mood === "suspicious" || mood === "idle") onFocus(input);
            if (!isPassword(input)) followCaret(input);
            else if (mood === "hide") maybeSneak();
        });
        for (const type of ["keyup", "click", "select"])
            input.addEventListener(type, () => { if (!isPassword(input) && mood === "watch") followCaret(input); });
        input.addEventListener("blur", () => {
            settle = setTimeout(() => {
                if (!form.contains(document.activeElement) || document.activeElement === form.querySelector('[type="submit"]')) {
                    if (mood !== "suspicious" && mood !== "caught") setMood("idle");
                }
            }, 120);
        });
    }

    // Show / hide the password; the line-up reacts while the field is in use.
    toggle?.addEventListener("click", () => {
        const show = password.type === "password";
        password.type = show ? "text" : "password";
        toggle.setAttribute("aria-pressed", String(show));
        toggle.setAttribute("aria-label", show ? toggle.dataset.labelHide : toggle.dataset.labelShow);
        setMood(show ? "peek" : "hide");
        password.focus({ preventScroll: true });
        const end = password.value.length;
        password.setSelectionRange(end, end);
    });
    toggle?.addEventListener("pointerdown", event => event.preventDefault()); // keep focus in the field

    form.addEventListener("auth:result", event => {
        if (event.detail.ok) {
            look(0, -0.4);
            setMood("caught");
        } else {
            setMood("suspicious");
            settle = setTimeout(() => {
                const active = document.activeElement;
                if (active instanceof HTMLInputElement && form.contains(active)) onFocus(active);
                else setMood("idle");
            }, 2200);
        }
    });

    // A likely typo in the email ("gmial.com", "gmail.con", a missing @): one of the suspects pipes up
    // with a speech bubble suggesting the fix, and one click puts it in the field.
    const email = form.querySelector('input[name="email"]');
    const scene = lineup.closest(".account__scene");
    if (email?.dataset.suggest && scene) {
        const domains = ["gmail.com", "yahoo.com", "hotmail.com", "outlook.com", "icloud.com", "live.com",
            "aol.com", "msn.com", "protonmail.com", "yandex.com", "mail.com", "gmx.com"];
        // Edits between two words, a swap of two neighbouring letters counting as one ("gmial").
        const distance = (a, b) => {
            const d = Array.from({ length: a.length + 1 }, (_, i) => [i, ...Array(b.length).fill(0)]);
            for (let k = 1; k <= b.length; k++) d[0][k] = k;
            for (let i = 1; i <= a.length; i++) {
                for (let k = 1; k <= b.length; k++) {
                    const cost = a[i - 1] === b[k - 1] ? 0 : 1;
                    d[i][k] = Math.min(d[i - 1][k] + 1, d[i][k - 1] + 1, d[i - 1][k - 1] + cost);
                    if (i > 1 && k > 1 && a[i - 1] === b[k - 2] && a[i - 2] === b[k - 1])
                        d[i][k] = Math.min(d[i][k], d[i - 2][k - 2] + 1);
                }
            }
            return d[a.length][b.length];
        };
        const suggest = raw => {
            const value = raw.trim().toLowerCase();
            if (!value) return null;
            const at = value.lastIndexOf("@");
            if (at < 0) {
                const known = domains.find(d => value.endsWith(d) && value.length > d.length);
                return known ? `${value.slice(0, -known.length)}@${known}` : null;
            }
            const local = value.slice(0, at), typed = value.slice(at + 1);
            if (!local || !typed || domains.includes(typed)) return null;
            // ".con", ".cmo" and the like are always ".com".
            const domain = typed.replace(/\.(con|cpm|cim|cmo|comm|xom|vom|om)$/, ".com");
            // "gmail" with no ending at all.
            const bare = domains.find(d => d.split(".")[0] === domain);
            if (bare) return `${local}@${bare}`;
            let best = null, bestDistance = 9;
            for (const d of domains) {
                const near = distance(domain, d);
                if (near < bestDistance) { best = d; bestDistance = near; }
            }
            if (best && bestDistance <= (domain.length > 6 ? 2 : 1)) return `${local}@${best}`;
            return domain !== typed ? `${local}@${domain}` : null;
        };

        // Where each suspect's head is, in the line-up's units.
        const heads = { 1: [94, 207], 2: [183, 188], 3: [286, 238], 4: [401, 210] };
        const tip = document.createElement("div");
        tip.className = "lineup-tip";
        tip.setAttribute("role", "status");
        tip.hidden = true;
        tip.innerHTML = '<p class="lineup-tip__text"></p><div class="lineup-tip__actions">' +
            '<button type="button" class="lineup-tip__yes"></button>' +
            '<button type="button" class="lineup-tip__close">×</button></div>';
        scene.append(tip);
        const yes = tip.querySelector(".lineup-tip__yes");
        const close = tip.querySelector(".lineup-tip__close");
        yes.textContent = email.dataset.suggestYes;
        close.setAttribute("aria-label", email.dataset.suggestClose);
        let shown = null, who = 0, dismissed = "", wait = 0;

        const place = () => {
            const matrix = lineup.getScreenCTM();
            if (!matrix || tip.hidden) return;
            const [hx, hy] = heads[who];
            const point = new DOMPoint(hx, hy).matrixTransform(matrix);
            const box = scene.getBoundingClientRect();
            const width = tip.offsetWidth;
            const left = Math.max(8, Math.min(box.width - width - 8, point.x - box.left - width / 2));
            tip.style.left = `${left}px`;
            tip.style.top = `${Math.max(8, point.y - box.top - tip.offsetHeight - 14)}px`;
            tip.style.setProperty("--tail", `${point.x - box.left - left}px`);
        };
        const hide = () => {
            tip.classList.remove("is-shown");
            tip.hidden = true;
            shown = null;
        };
        const show = fix => {
            if (fix === shown) return;
            let n;
            do n = 1 + Math.floor(Math.random() * 4); while (n === who);
            who = n;
            shown = fix;
            const [before, after] = email.dataset.suggest.split("{0}");
            const text = tip.querySelector(".lineup-tip__text");
            text.textContent = before;
            const strong = document.createElement("strong");
            strong.dir = "ltr";
            strong.textContent = fix;
            text.append(strong, after ?? "");
            // No line-up on small screens: the hint goes under the email field.
            const inline = !scene.offsetWidth;
            tip.classList.toggle("is-inline", inline);
            (inline ? email.closest(".mb-3") ?? email.parentElement : scene).append(tip);
            tip.hidden = false;
            if (inline) tip.style.left = tip.style.top = ""; else place();
            requestAnimationFrame(() => tip.classList.add("is-shown"));
        };
        const check = () => {
            const fix = suggest(email.value);
            if (fix && fix !== dismissed) show(fix); else hide();
        };

        email.addEventListener("input", () => {
            clearTimeout(wait);
            if (shown && suggest(email.value) !== shown) hide();
            wait = setTimeout(check, 900);
        });
        email.addEventListener("blur", () => { clearTimeout(wait); check(); });
        yes.addEventListener("pointerdown", event => event.preventDefault());
        yes.addEventListener("click", () => {
            email.value = shown;
            clearTimeout(wait);
            hide();
            email.dispatchEvent(new Event("input", { bubbles: true }));
            clearTimeout(wait);
            email.focus();
        });
        close.addEventListener("click", () => { dismissed = shown; hide(); });
        addEventListener("resize", place);
    }

    // Playing with the line-up: question a suspect, push the lamp, look through the magnifying glass.
    if (scene) {
        const toScene = (x, y) => new DOMPoint(x, y).matrixTransform(lineup.getScreenCTM().inverse());
        const heads = { 1: [94, 207], 2: [183, 188], 3: [286, 238], 4: [401, 210] };
        const suspects = [...lineup.querySelectorAll(".lineup__cast > .suspect")];

        // A speech bubble over a point of the line-up.
        const bubble = extra => {
            const el = document.createElement("div");
            el.className = `lineup-tip ${extra}`;
            el.setAttribute("role", "status");
            el.hidden = true;
            el.innerHTML = '<p class="lineup-tip__text"></p>';
            scene.append(el);
            let timer = 0;
            return {
                el,
                show(text, x, y, ms) {
                    el.querySelector(".lineup-tip__text").textContent = text;
                    el.hidden = false;
                    const p = new DOMPoint(x, y).matrixTransform(lineup.getScreenCTM());
                    const box = scene.getBoundingClientRect();
                    const width = el.offsetWidth;
                    const left = Math.max(8, Math.min(box.width - width - 8, p.x - box.left - width / 2));
                    el.style.left = `${left}px`;
                    el.style.top = `${Math.max(8, p.y - box.top - el.offsetHeight - 14)}px`;
                    el.style.setProperty("--tail", `${p.x - box.left - left}px`);
                    requestAnimationFrame(() => el.classList.add("is-shown"));
                    clearTimeout(timer);
                    if (ms) timer = setTimeout(this.hide, ms);
                },
                hide() { clearTimeout(timer); el.classList.remove("is-shown"); el.hidden = true; },
            };
        };


        // The angle (in --swing units) that turns the lamp onto a spot on the floor.
        const beamAt = x => Math.max(-5, Math.min(5, -Math.atan2(x - 222, 935) * 180 / Math.PI / 3.2));

        // Questioning: the lamp turns on the suspect and he answers. Ask again and he cracks a little more.
        const say = bubble("lineup-tip--say");
        const pressure = {};
        let aimTimer = 0;
        const aim = suspect => {
            if (reduced) return;
            lamp.ease = 0.3;
            lamp.hold = beamAt(parseFloat(suspect.style.getPropertyValue("--cx")));
            clearTimeout(aimTimer);
            aimTimer = setTimeout(lamp.release, 2600);
        };

        // Accusing: once every clue has turned up, the visitor can point at the one who did it. A
        // stamp lands on him; the right one puts his hands up and the case is closed.
        const cards = { 1: [94.3, 300], 2: [182.5, 292], 3: [285.2, 330], 4: [401.2, 320] };
        const stamps = [];
        let accusing = false, closed = false, accuseButton = null;
        const placeStamp = ({ el, x, y }) => {
            const p = new DOMPoint(x, y).matrixTransform(lineup.getScreenCTM());
            const box = scene.getBoundingClientRect();
            el.style.left = `${p.x - box.left}px`;
            el.style.top = `${p.y - box.top}px`;
        };
        const stamp = (text, x, y, kind) => {
            const el = document.createElement("div");
            el.className = `lineup-stamp lineup-stamp--${kind}`;
            el.textContent = text;
            el.setAttribute("role", "status");
            scene.append(el);
            stamps.push({ el, x, y });
            placeStamp(stamps.at(-1));
        };
        addEventListener("resize", () => stamps.forEach(placeStamp));
        // The judge's gavel drops into the corner once the clues are in. Take it up and the pointer
        // becomes the gavel; bring it down on a suspect to accuse him.
        const gavelArt =
            '<svg viewBox="0 0 80 80" aria-hidden="true"><defs>' +
            '<linearGradient id="lineup-gv-wood" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#a06d36"/><stop offset="0.45" stop-color="#6e4219"/><stop offset="1" stop-color="#341b07"/></linearGradient>' +
            '<linearGradient id="lineup-gv-handle" x1="0" y1="0" x2="1" y2="0"><stop offset="0" stop-color="#3a1f08"/><stop offset="0.4" stop-color="#8a5a2b"/><stop offset="1" stop-color="#3a1f08"/></linearGradient>' +
            '<linearGradient id="lineup-gv-brass" x1="0" y1="0" x2="0" y2="1"><stop offset="0" stop-color="#f3d68c"/><stop offset="0.5" stop-color="#b8862f"/><stop offset="1" stop-color="#6b4712"/></linearGradient>' +
            '</defs><g id="lineup-gavel-art">' +
            '<rect x="29" y="27" width="6" height="46" rx="3" fill="url(#lineup-gv-handle)"/>' +
            '<rect x="27.5" y="69" width="9" height="8" rx="4" fill="url(#lineup-gv-wood)"/>' +
            '<rect x="27.5" y="25.5" width="9" height="4.5" rx="1.2" fill="url(#lineup-gv-brass)"/>' +
            '<rect x="8" y="7" width="48" height="20" rx="4" fill="url(#lineup-gv-wood)"/>' +
            '<rect x="5.5" y="9" width="5" height="16" rx="2.2" fill="#2a1507"/>' +
            '<rect x="53.5" y="9" width="5" height="16" rx="2.2" fill="#2a1507"/>' +
            '<rect x="14.5" y="7" width="3.5" height="20" fill="url(#lineup-gv-brass)"/>' +
            '<rect x="46" y="7" width="3.5" height="20" fill="url(#lineup-gv-brass)"/>' +
            '<rect x="10" y="10" width="44" height="2.4" rx="1.2" fill="rgba(255,232,190,0.28)"/>' +
            '</g></svg>';
        let hand = null, pickHint = null;
        const setAccusing = on => {
            accusing = on;
            lineup.classList.toggle("is-accusing", on);
            scene.classList.toggle("is-accusing", on);
            accuseButton.setAttribute("aria-pressed", String(on));
            accuseButton.setAttribute("aria-label", on ? lineup.dataset.accusePick : lineup.dataset.accuse);
            if (on) {
                pickHint = document.createElement("p");
                pickHint.className = "lineup-hint lineup-hint--accuse";
                pickHint.textContent = lineup.dataset.accusePick;
                scene.append(pickHint);
            } else {
                pickHint?.remove();
                pickHint = null;
            }
        };
        const unlock = () => {
            if (accuseButton || closed || !lineup.dataset.accuse) return;
            accuseButton = document.createElement("button");
            accuseButton.type = "button";
            accuseButton.className = "lineup-gavel";
            accuseButton.title = lineup.dataset.accuse;
            accuseButton.innerHTML = gavelArt + '<span class="lineup-gavel__label"></span>';
            accuseButton.querySelector(".lineup-gavel__label").textContent = lineup.dataset.accuse;
            scene.append(accuseButton);
            // The gavel in hand follows the pointer over the scene.
            hand = document.createElement("div");
            hand.className = "lineup-gavel-hand";
            hand.setAttribute("aria-hidden", "true");
            hand.innerHTML = '<svg viewBox="0 0 80 80"><use href="#lineup-gavel-art"/></svg>';
            scene.append(hand);
            scene.addEventListener("pointermove", event => {
                if (!accusing) return;
                const box = scene.getBoundingClientRect();
                hand.style.translate = `${event.clientX - box.left}px ${event.clientY - box.top}px`;
            });
            setAccusing(false);
            accuseButton.addEventListener("click", () => setAccusing(!accusing));
            addEventListener("keydown", event => { if (event.key === "Escape" && accusing) setAccusing(false); });
        };
        const accuse = (suspect, n) => {
            if (suspect.dataset.verdict) return;
            // Bang: the gavel comes down, then the verdict.
            hand.classList.remove("is-slam");
            void hand.offsetWidth;
            hand.classList.add("is-slam");
            setTimeout(() => { hand.classList.remove("is-slam"); setAccusing(false); verdict(suspect, n); }, 260);
        };
        const verdict = (suspect, n) => {
            const guilty = String(n) === lineup.dataset.culprit;
            suspect.dataset.verdict = guilty ? "guilty" : "innocent";
            delete suspect.dataset.pressure;
            aim(suspect);
            stamp(guilty ? lineup.dataset.guilty : lineup.dataset.innocent, ...cards[n], guilty ? "guilty" : "innocent");
            setTimeout(() => say.show(suspect.dataset.protest ?? "", ...heads[n], 4600), 350);
            if (guilty) {
                closed = true;
                accuseButton?.remove();
                hand?.remove();
                for (const other of suspects) delete other.dataset.pressure;
                setTimeout(() => stamp(lineup.dataset.closed, 229.5, 120, "closed"), 1400);
            }
        };
        for (const suspect of suspects) {
            const n = Number(suspect.className.baseVal.match(/suspect--(\d)/)[1]);
            const lines = (suspect.dataset.lines ?? "").split("|");
            let calm = 0;
            suspect.addEventListener("click", () => {
                if (mood === "caught") return;
                if (accusing) return accuse(suspect, n);
                if (suspect.dataset.verdict === "guilty") return;
                pressure[n] = (pressure[n] ?? 0) % lines.length + 1;
                for (const other of suspects) if (other !== suspect) delete other.dataset.pressure;
                // Three looks as he cracks (faces the light, looks away, breaks), spread over his lines.
                suspect.dataset.pressure = String(Math.min(3, 1 + Math.floor((pressure[n] - 1) * 3 / lines.length)));
                const line = lines[pressure[n] - 1];
                say.show(line, ...heads[n], 2400 + line.length * 45);
                aim(suspect);
                clearTimeout(calm);
                calm = setTimeout(() => { delete suspect.dataset.pressure; pressure[n] = 0; }, 9000);
            });
        }

        // Grab the lamp and push it: it follows the pointer around its hook, and swings on when let go.
        const fixture = lineup.querySelector("[data-lamp]");
        if (!reduced && fixture) {
            fixture.setAttribute("data-act", "");
            const turn = event => {
                const p = toScene(event.clientX, event.clientY);
                return -Math.atan2(p.x - 222, p.y + 455) * 180 / Math.PI / 3.2;
            };
            let offset = 0;
            fixture.addEventListener("pointerdown", event => {
                event.preventDefault();
                clearTimeout(aimTimer);
                fixture.setPointerCapture(event.pointerId);
                const now = lamp.angle;
                offset = now - turn(event);
                lamp.ease = 0.06;
                lamp.hold = now;
                lineup.classList.add("is-grabbing");
            });
            fixture.addEventListener("pointermove", event => {
                if (!fixture.hasPointerCapture(event.pointerId)) return;
                lamp.hold = Math.max(-5, Math.min(5, turn(event) + offset));
            });
            const drop = () => { lamp.release(); lineup.classList.remove("is-grabbing"); };
            fixture.addEventListener("pointerup", drop);
            fixture.addEventListener("pointercancel", drop);
        }

        // The pointer is a magnifying glass (cursor.js): under its lens the scene shows bigger, and
        // each suspect has a hidden clue that only shows through it.
        const lens = lineup.querySelector("[data-lens]");
        const zoom = lens?.querySelector(".lens__zoom");
        if (lens && zoom) {
            const power = 2;
            const clip = lens.querySelector(".lens__clip");
            const clues = [...lineup.querySelectorAll("#lineup-clues .clue")].map(clue => ({
                id: clue.dataset.clue, x: +clue.dataset.x, y: +clue.dataset.y, name: clue.dataset.name,
            }));
            const found = new Set();
            const note = bubble("lineup-tip--clue");
            let showing = null, frame = 0, px = 0, py = 0, over = false;
            const copies = () => {
                if (zoom.childElementCount) return;
                for (const id of ["lineup-wall", "lineup-cast", "lineup-clues"]) {
                    const use = document.createElementNS("http://www.w3.org/2000/svg", "use");
                    use.setAttribute("href", `#${id}`);
                    zoom.append(use);
                }
            };
            const off = () => {
                if (lens.hasAttribute("hidden")) return;
                lens.setAttribute("hidden", "");
                zoom.replaceChildren();
                if (showing) { note.hide(); showing = null; }
            };
            const update = () => {
                frame = 0;
                // Only while the glass itself is showing (not the pin over the lamp, nor the gavel, nor while caught).
                // (cursor.js may load after this script, so the glass is looked up here.)
                const glass = document.querySelector(".site-cursor__lens");
                if (!over || accusing || !glass || glass.closest(".site-cursor")?.dataset.mode !== "lens" || mood === "caught") return off();
                const matrix = lineup.getScreenCTM();
                if (!matrix) return off();
                const at = toScene(px, py);
                const radius = glass.getBoundingClientRect().width / 2 / matrix.a;
                copies();
                lens.removeAttribute("hidden");
                lens.style.translate = `${at.x}px ${at.y}px`;
                clip.setAttribute("r", radius.toFixed(2));
                zoom.setAttribute("transform", `scale(${power}) translate(${-at.x} ${-at.y})`);
                const clue = clues.find(c => Math.hypot(c.x - at.x, c.y - at.y) < radius * 0.6);
                if (!clue) {
                    if (showing) { note.hide(); showing = null; }
                    return;
                }

                found.add(clue.id);
                if (found.size === clues.length) unlock();
                const count = (lineup.dataset.clueCount ?? "{0}/{1}").replace("{0}", found.size).replace("{1}", clues.length);
                showing = `${clue.name} (${count})`;
                note.show(showing, at.x, at.y - radius - 3);
            };
            lineup.addEventListener("pointermove", event => {
                if (event.pointerType !== "mouse") return;
                over = true;
                px = event.clientX;
                py = event.clientY;
                frame ||= requestAnimationFrame(update);
            });
            lineup.addEventListener("pointerleave", () => { over = false; off(); });
        }
    }

    // Idle: the eyes follow the pointer (desktop pointers only).
    if (matchMedia("(pointer: fine)").matches) {
        let frame = 0, px = 0, py = 0;
        addEventListener("pointermove", event => {
            px = event.clientX;
            py = event.clientY;
            frame ||= requestAnimationFrame(() => {
                frame = 0;
                if (mood === "idle") lookAt(px, py);
            });
        }, { passive: true });
    }

    // Each suspect blinks on their own, every few seconds.
    if (!reduced) {
        for (const suspect of lineup.querySelectorAll(".suspect")) {
            const blink = () => {
                if (mood === "idle" || mood === "watch") {
                    suspect.classList.add("is-blinking");
                    setTimeout(() => suspect.classList.remove("is-blinking"), 130);
                }
                setTimeout(blink, 2200 + Math.random() * 4200);
            };
            setTimeout(blink, 600 + Math.random() * 3000);
        }
    }
})();
