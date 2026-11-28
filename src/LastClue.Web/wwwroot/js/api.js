"use strict";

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
