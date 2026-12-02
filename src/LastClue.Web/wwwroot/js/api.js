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
