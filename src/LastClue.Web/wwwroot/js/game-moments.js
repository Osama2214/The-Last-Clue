"use strict";

// The game's big moments, drawn over the board: the case file and the secret role when a game
// opens, a card for each new round and phase, a stamp on each new clue, the arrest and the case
// closing. Each card fades in once (a short animation on the card only; the dim layer behind it
// does not move). game.js decides when; this file only draws.
const gameMoments = (() => {
    const stage = document.querySelector("[data-stage]");
    const card = document.querySelector("[data-stage-card]");
    const toasts = document.querySelector("[data-toasts]");
    let closeTimer = null;
    let onClose = null;
    let returnFocus = null;

    const el = (tag, className, text) => {
        const node = document.createElement(tag);
        if (className) node.className = className;
        if (text !== undefined && text !== null) node.textContent = text;
        return node;
    };

    function hide() {
        if (!stage || stage.hidden) return;
        clearTimeout(closeTimer);
        stage.hidden = true;
        card.replaceChildren();
        const done = onClose;
        onClose = null;
        if (returnFocus && document.contains(returnFocus)) returnFocus.focus({ preventScroll: true });
        returnFocus = null;
        if (done) done();
    }

    // Shows one card. autoClose (ms) closes it by itself; a card with a button waits for it.
    function show(parts, options = {}) {
        if (!stage || !card) return;
        clearTimeout(closeTimer);
        if (stage.hidden) returnFocus = document.activeElement;
        card.className = "game-stage__card" + (options.variant ? " game-stage__card--" + options.variant : "");
        card.replaceChildren(...parts);
        stage.hidden = false;
        onClose = options.onClose || null;
        // The card restarts its entrance each time.
        card.style.animation = "none";
        void card.offsetWidth;
        card.style.animation = "";
        const primary = card.querySelector("button");
        (primary || card).focus({ preventScroll: true });
        if (options.autoClose) closeTimer = setTimeout(hide, options.autoClose);
    }

    function isOpen() {
        return Boolean(stage && !stage.hidden);
    }

    // A card that waits for the player's button (the case file, the role) is not pushed aside.
    function isWaiting() {
        return isOpen() && Boolean(card.querySelector("button"));
    }

    if (stage) {
        stage.addEventListener("click", event => {
            if (event.target === stage && !card.querySelector("[data-stage-locked]")) hide();
        });
        document.addEventListener("keydown", event => {
            if (event.key === "Escape" && isOpen() && !card.querySelector("[data-stage-locked]")) hide();
        });
    }

    function button(label, onClick, primary = true) {
        const node = el("button", "home__btn game-stage__btn" + (primary ? " home__btn--primary" : ""), label);
        node.type = "button";
        node.addEventListener("click", onClick);
        return node;
    }

    // ---------- The opening: the case file, then the player's secret role ----------
    const goals = {
        Detective: "Find the criminal before your accusations run out.",
        Innocent: "Clear your name and help the detective find the truth.",
        Criminal: "Mislead the detectives and do not get caught."
    };

    function roleCard(view, story, done) {
        const role = view.role || "";
        const icon = el("img", "game-stage__role-icon");
        icon.src = "/img/roles/" + role.toLowerCase() + ".webp";
        icon.alt = "";
        icon.width = 96;
        icon.height = 96;

        const parts = [
            el("p", "game-stage__kicker", t("Your secret role")),
            icon,
            el("h2", "game-stage__title game-stage__title--role", t(role)),
        ];
        if (story) {
            const character = el("p", "game-stage__character", story);
            character.dir = "auto";
            parts.push(character);
        }
        if (goals[role]) {
            parts.push(el("p", "game-stage__goal", t(goals[role])));
        }
        const stamp = el("span", "game-stage__stamp", t("Confidential"));
        stamp.setAttribute("aria-hidden", "true");
        parts.push(stamp);
        parts.push(el("div", "game-stage__actions"));
        parts.at(-1).append(button(t("Start the investigation"), hide));
        show(parts, { variant: "role", onClose: done });
    }

    // story: the player's own place in the case ("the night guard…"), shown on the role card.
    function intro(state, story, done) {
        const suspects = (state.publicPlayers || []).filter(player => !player.isDetective);
        const list = el("ul", "game-stage__suspects");
        suspects.forEach(player => {
            const item = el("li", "game-stage__suspect");
            item.append(avatarElement(player.name, player.avatarSeed, "game-stage__suspect-photo"));
            const text = el("span", "game-stage__suspect-text");
            // The player's own name leads; the case's role for them sits under it.
            const who = el("strong", null, player.name || player.characterName || player.characterKey || "");
            who.dir = "auto";
            text.append(who);
            if (player.characterRole) {
                const role = el("span", null, player.characterRole);
                role.dir = "auto";
                text.append(role);
            }
            item.append(text);
            list.append(item);
        });

        const briefing = el("p", "game-stage__briefing", state.briefing || "");
        briefing.dir = "auto";
        const actions = el("div", "game-stage__actions");
        const view = state.myPrivateView;
        actions.append(button(view ? t("Next: your role") : t("Open the case"), () => {
            if (view) roleCard(view, story, done);
            else hide();
        }));

        show([
            el("p", "game-stage__kicker", t("A new case")),
            el("h2", "game-stage__title", t("The case file")),
            briefing,
            el("h3", "game-stage__subtitle", t("The suspects")),
            list,
            actions
        ], { variant: "intro", onClose: view ? null : done });
    }

    // ---------- A new round or phase ----------
    const hints = {
        Briefing: { any: "Read the briefing and get to know the suspects." },
        Statements: {
            Detective: "Listen to the suspects' statements.",
            any: "Write your statement: where were you, and what did you see?"
        },
        Questioning: {
            Detective: "Question the suspects and look for the contradiction.",
            any: "Get ready: the detective may question you."
        },
        ClueRelease: { any: "A new clue is on the table." },
        Accusation: {
            Detective: "Time to accuse. Choose carefully.",
            any: "The detective is choosing whom to accuse…"
        }
    };

    function phase(round, phaseName, role) {
        const hint = hints[phaseName] ? (hints[phaseName][role] || hints[phaseName].any) : "";
        show([
            el("p", "game-stage__kicker", t("Round {0}", round)),
            el("h2", "game-stage__title game-stage__title--phase", t(phaseName)),
            el("p", "game-stage__goal", hint ? t(hint) : "")
        ], { variant: "phase", autoClose: 2600 });
    }

    // ---------- An arrest ----------
    function arrest(player, innocent, tally) {
        const photo = el("span", "game-stage__mugshot");
        photo.append(avatarElement(player?.name, player?.avatarSeed, "game-stage__mugshot-photo"));
        const stamp = el("span", "game-stage__verdict", innocent ? t("Innocent") : t("Guilty"));
        stamp.setAttribute("aria-hidden", "true");
        photo.append(stamp);
        const name = el("h2", "game-stage__title", player?.name || "");
        name.dir = "auto";
        show([
            el("p", "game-stage__kicker", t("Arrest")),
            photo,
            name,
            el("p", "game-stage__goal", innocent ? t("Wrong person: they were innocent. The case goes on.") : t("The criminal is behind bars.")),
            el("p", "game-stage__goal game-stage__tally", tally || "")
        ], { variant: "arrest", autoClose: 4600 });
    }

    // ---------- An accusation opens a trial ----------
    function accusation(player, evidenceCount, isMe) {
        const photo = el("span", "game-stage__mugshot");
        photo.append(avatarElement(player?.name, player?.avatarSeed, "game-stage__mugshot-photo"));
        const name = el("h2", "game-stage__title", player?.name || "");
        name.dir = "auto";
        show([
            el("p", "game-stage__kicker", t("Accusation!")),
            photo,
            name,
            el("p", "game-stage__goal", evidenceCount
                ? t("The detective accuses them with {0} pieces of evidence.", evidenceCount)
                : t("The detective accuses them without evidence.")),
            el("p", "game-stage__goal", isMe ? t("Defend yourself before the vote.") : t("Discuss, then vote."))
        ], { variant: "arrest", autoClose: 3800 });
    }

    // ---------- A short announcement ----------
    function banner(kicker, title, line) {
        show([
            el("p", "game-stage__kicker", kicker),
            el("h2", "game-stage__title game-stage__title--phase", title),
            el("p", "game-stage__goal", line || "")
        ], { variant: "phase", autoClose: 2800 });
    }

    // ---------- A random event: a blackout, a witness, a note, a surprise clue ----------
    function incident(kind, kicker, title, line) {
        const text = el("p", "game-stage__goal game-stage__incident-text", line || "");
        text.dir = "auto";
        show([
            el("p", "game-stage__kicker", kicker),
            el("h2", "game-stage__title game-stage__title--phase", title),
            text
        ], { variant: "incident game-stage__card--" + kind, autoClose: 5200 });
    }

    // ---------- The case closes: the stamp comes down, then the truth (the result page) ----------
    function closing() {
        const stamp = el("img", "game-stage__closed");
        stamp.src = stage?.dataset.closedSrc || "";
        stamp.alt = "";
        const locked = el("p", "game-stage__goal", t("Revealing the truth…"));
        locked.dataset.stageLocked = "true";
        show([
            stamp,
            el("h2", "game-stage__title", t("Case closed")),
            locked
        ], { variant: "closing" });
    }

    // ---------- A small note at the bottom of the screen ----------
    function toast(message) {
        if (!toasts) return;
        const note = el("p", "game-toast", message);
        toasts.append(note);
        setTimeout(() => note.remove(), 3200);
    }

    return { intro, phase, arrest, accusation, banner, incident, closing, toast, isOpen, isWaiting, hide };
})();
