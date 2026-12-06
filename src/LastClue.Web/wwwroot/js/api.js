"use strict";

// Interface text. The English text is the key; the layout embeds the translations for the current
// language, and a missing entry shows the English key. "{0}", "{1}"... are replaced by the arguments.
function siteText() {
    if (!window.__lastClueText) {
        try {
            window.__lastClueText = JSON.parse(document.getElementById("site-text")?.textContent || "{}");
        } catch {
            window.__lastClueText = {};
        }
    }
    return window.__lastClueText;
}

function hasText(key) {
    return Object.prototype.hasOwnProperty.call(siteText(), key);
}

function t(key, ...args) {
    const text = hasText(key) ? siteText()[key] : key;
    return text.replace(/\{(\d+)\}/g, (match, index) => index < args.length ? String(args[index]) : match);
}

// A player's picture. The seed is the key of the picture they chose, or the random seed they got at
// sign-up, which maps to a picture the same way the server does (LocalAvatarService).
function avatarUrl(seed) {
    let keys = window.__lastClueAvatars;
    if (!keys) {
        try {
            keys = JSON.parse(document.getElementById("avatar-set")?.textContent || "[]");
        } catch {
            keys = [];
        }
        window.__lastClueAvatars = keys;
    }
    const value = String(seed || "");
    if (keys.includes(value)) return "/img/avatars/" + value + ".webp";
    if (!keys.length || !/^[0-9a-f]{32}$/i.test(value)) return null;
    return "/img/avatars/" + keys[parseInt(value.slice(0, 8), 16) % keys.length] + ".webp";
}

// The same avatar markup as the _Avatar partial: initials under the picture.
function avatarElement(name, seed, extraClass) {
    const avatar = document.createElement("span");
    avatar.className = "avatar" + (extraClass ? " " + extraClass : "");
    avatar.setAttribute("aria-hidden", "true");
    const letters = document.createElement("span");
    letters.className = "avatar-initials";
    const text = String(name || "").trim();
    letters.textContent = text ? Array.from(text)[0].toUpperCase() : "?";
    avatar.appendChild(letters);
    const source = avatarUrl(seed);
    if (source) {
        const image = document.createElement("img");
        image.src = source;
        image.alt = "";
        image.width = 40;
        image.height = 40;
        image.addEventListener("error", () => { image.hidden = true; });
        avatar.appendChild(image);
    }
    return avatar;
}

// The message for an API error: the translated server message, else the translated text for its
// error code, else the server message as sent, else the caller's fallback.
function apiMessage(problem, fallback) {
    if (problem?.message && hasText(problem.message)) return t(problem.message);
    if (problem?.code && hasText("error:" + problem.code)) return t("error:" + problem.code);
    return problem?.message || t(fallback);
}

async function apiWrite(path, method, body, extraHeaders) {
    const url = new URL(path, location.origin);
    if (url.origin !== location.origin) {
        throw new Error("API requests must use the same origin.");
    }

    const token = document.querySelector('meta[name="csrf-token"]').content;
    const headers = Object.assign({ "X-CSRF-TOKEN": token }, extraHeaders || {});
    if (body !== undefined) {
        headers["Content-Type"] = "application/json";
    }

    return fetch(url, {
        method,
        headers,
        body: body === undefined ? undefined : JSON.stringify(body),
        credentials: "same-origin"
    });
}

async function apiRead(path) {
    const url = new URL(path, location.origin);
    if (url.origin !== location.origin) {
        throw new Error("API requests must use the same origin.");
    }

    const response = await fetch(url, { credentials: "same-origin" });
    if (!response.ok) {
        const error = new Error("The request failed.");
        error.status = response.status;
        throw error;
    }
    return response.json();
}
