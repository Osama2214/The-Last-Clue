"use strict";

// Admin screens: every change goes through the audited admin API (with the CSRF header from
// api.js). On success the page reloads to show the stored state; on failure the server's
// message is shown next to the control.
(function () {
    const pageError = document.querySelector("[data-admin-error]");

    async function errorMessage(response) {
        try {
            const body = await response.json();
            if (body && typeof body.message === "string") return body.message;
        } catch (_) { /* not JSON */ }
        return "The change could not be saved (HTTP " + response.status + ").";
    }

    function show(target, message) {
        const element = target || pageError;
        if (!element) return;
        element.textContent = message;
        element.hidden = false;
    }

    async function send(method, url, body, errorTarget, button) {
        if (button) button.disabled = true;
        try {
            const response = await apiWrite(url, method, body);
            if (response.ok) {
                location.reload();
                return;
            }
            show(errorTarget, await errorMessage(response));
        } catch (_) {
            show(errorTarget, "The server could not be reached. Try again.");
        } finally {
            if (button) button.disabled = false;
        }
    }

    document.addEventListener("click", event => {
        const button = event.target.closest("[data-admin-action]");
        if (!button) return;
        if (button.dataset.confirm && !confirm(button.dataset.confirm)) return;
        const body = button.dataset.body ? JSON.parse(button.dataset.body) : undefined;
        send(button.dataset.method || "POST", button.dataset.url, body, null, button);
    });

    document.querySelectorAll("form[data-admin-review]").forEach(form => {
        form.addEventListener("submit", event => {
            event.preventDefault();
            const body = {};
            form.querySelectorAll("input[type=checkbox]").forEach(box => { body[box.name] = box.checked; });
            send("POST", form.dataset.url, body, null, form.querySelector("button"));
        });
    });

    const settingsForm = document.querySelector("form[data-admin-settings]");
    if (settingsForm) {
        settingsForm.addEventListener("submit", event => {
            event.preventDefault();
            const field = settingsForm.querySelector("textarea");
            const fieldError = settingsForm.querySelector("[data-field-error]");
            fieldError.hidden = true;
            let values;
            try {
                values = JSON.parse(field.value);
            } catch (_) {
                show(fieldError, "This is not valid JSON.");
                field.focus();
                return;
            }
            send("PUT", "/api/v1/admin/settings", values, fieldError, settingsForm.querySelector("button"));
        });
    }
})();
