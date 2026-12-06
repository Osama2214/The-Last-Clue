"use strict";

// The profile page's edit panel: the player's display name and the picture others see.
(() => {
    const toggle = document.querySelector("[data-profile-edit]");
    const form = document.getElementById("profileEdit");
    if (!toggle || !form) return;

    const name = form.elements.namedItem("displayName");
    const error = form.querySelector(".profile-edit__error");
    const save = form.querySelector('button[type="submit"]');
    const startName = name.value;
    const startAvatar = form.querySelector('input[name="avatar"]:checked')?.value;
    const startTitle = form.querySelector('input[name="title"]:checked')?.value;

    function showError(message) {
        error.textContent = message;
        error.hidden = !message;
    }

    const still = window.matchMedia("(prefers-reduced-motion: reduce)");
    let running = null;

    // The panel unfolds from the folder: its height, spacing and opacity grow from nothing, then
    // the pictures drop in one after another. Closing plays the fold back.
    function unfold(opening) {
        running?.cancel();
        if (still.matches) return Promise.resolve();
        const style = getComputedStyle(form);
        const full = {
            height: `${form.offsetHeight}px`,
            paddingTop: style.paddingTop,
            paddingBottom: style.paddingBottom,
            marginTop: style.marginTop,
            opacity: 1,
            transform: "translateY(0)"
        };
        const folded = { height: "0px", paddingTop: "0px", paddingBottom: "0px", marginTop: "0px", opacity: 0, transform: "translateY(-0.6rem)" };
        form.style.overflow = "hidden";
        running = form.animate(opening ? [folded, full] : [full, folded], {
            duration: opening ? 420 : 300,
            easing: "cubic-bezier(0.22, 1, 0.36, 1)"
        });
        if (opening) {
            form.querySelectorAll(".profile-edit__avatar").forEach((item, i) => item.animate(
                [{ opacity: 0, transform: "translateY(-0.5rem) scale(0.85)" }, { opacity: 1, transform: "none" }],
                { duration: 320, delay: 140 + i * 35, easing: "ease-out", fill: "backwards" }));
        }
        const done = running.finished.then(() => { form.style.overflow = ""; running = null; });
        return done.catch(() => {});
    }

    async function open(isOpen) {
        toggle.setAttribute("aria-expanded", String(isOpen));
        if (isOpen) {
            form.hidden = false;
            name.focus({ preventScroll: true });
            await unfold(true);
            return;
        }
        await unfold(false);
        if (toggle.getAttribute("aria-expanded") === "true") return; // reopened mid-fold
        form.hidden = true;
        name.value = startName;
        const start = form.querySelector(`input[name="avatar"][value="${CSS.escape(startAvatar || "")}"]`);
        if (start) start.checked = true;
        const title = form.querySelector(`input[name="title"][value="${CSS.escape(startTitle || "")}"]`);
        if (title) title.checked = true;
        showError("");
    }

    toggle.addEventListener("click", () => open(toggle.getAttribute("aria-expanded") !== "true"));
    form.querySelector("[data-profile-cancel]").addEventListener("click", () => {
        open(false);
        toggle.focus();
    });

    form.addEventListener("submit", async event => {
        event.preventDefault();
        const displayName = name.value.trim();
        const avatar = form.querySelector('input[name="avatar"]:checked')?.value;
        // Pages without the title picker leave the title as it is.
        const title = form.querySelector('input[name="title"]:checked')?.value;
        if (!displayName) {
            showError(t("Enter a display name."));
            name.focus();
            return;
        }
        if (!avatar) {
            showError(t("Choose one of the pictures."));
            return;
        }

        showError("");
        save.disabled = true;
        try {
            const response = await apiWrite("/api/v1/profiles/me", "PUT", title === undefined ? { displayName, avatar } : { displayName, avatar, title });
            if (response.ok) {
                location.reload();
                return;
            }
            const problem = await response.json().catch(() => null);
            showError(apiMessage(problem, "Could not save your profile. Try again."));
        } catch {
            showError(t("Could not save your profile. Try again."));
        }
        save.disabled = false;
    });
})();
