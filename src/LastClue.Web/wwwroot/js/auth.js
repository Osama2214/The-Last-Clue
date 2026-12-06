"use strict";

// Only same-site paths are followed, so a crafted ReturnUrl cannot send players to another site.
function localReturnUrl() {
    const value = new URLSearchParams(location.search).get("ReturnUrl");
    return value && value.startsWith("/") && !value.startsWith("//") && !value.startsWith("/\\") ? value : null;
}

// Our own, translated messages instead of the browser's validation bubbles (forms carry novalidate).
// Each field names its messages in data-missing / data-invalid / data-short.
function fieldProblem(input) {
    const v = input.validity;
    if (v.valueMissing || (input.required && !input.value.trim())) return input.dataset.missing;
    if (v.typeMismatch) return input.dataset.invalid;
    if (v.tooShort) return input.dataset.short;
    return input.validationMessage || null;
}

function announce(form, ok) {
    form.dispatchEvent(new CustomEvent("auth:result", { bubbles: true, detail: { ok } }));
}

for (const form of document.querySelectorAll("[data-auth-form]")) {
    form.addEventListener("submit", async event => {
        event.preventDefault();
        const action = form.dataset.authForm;
        const submit = form.querySelector('button[type="submit"]');
        const error = form.querySelector("[data-form-error]") || document.querySelector("[data-global-error]");
        const fields = form.querySelectorAll("[data-field-error]");
        error.hidden = true;
        for (const field of fields) {
            field.textContent = "";
            form.elements.namedItem(field.dataset.fieldError)?.removeAttribute("aria-invalid");
        }

        let firstInvalid = null;
        for (const field of fields) {
            const input = form.elements.namedItem(field.dataset.fieldError);
            if (!(input instanceof HTMLInputElement)) continue;
            const problem = fieldProblem(input);
            if (problem) {
                field.textContent = problem;
                input.setAttribute("aria-invalid", "true");
                firstInvalid ||= input;
            }
        }
        if (firstInvalid) {
            firstInvalid.focus();
            announce(form, false);
            return;
        }

        const body = action === "logout" ? undefined : Object.fromEntries(new FormData(form));
        const label = submit.textContent;
        submit.disabled = true;
        if (submit.dataset.busyText) submit.textContent = submit.dataset.busyText;
        form.setAttribute("aria-busy", "true");

        try {
            const response = await apiWrite("/api/v1/auth/" + action, "POST", body);
            if (response.ok) {
                announce(form, true);
                const returnUrl = localReturnUrl();
                const next = action === "register"
                    ? "/Account/Login" + (returnUrl ? "?ReturnUrl=" + encodeURIComponent(returnUrl) : "")
                    : returnUrl || "/";
                // Let the line-up put its hands up for a moment before the page changes.
                setTimeout(() => location.assign(next), form.closest(".account") ? 650 : 0);
                return;
            }

            const problem = await response.json();
            error.textContent = apiMessage(problem, "The request could not be completed.");
            error.hidden = false;
            for (const field of fields) {
                const message = problem.fields?.[field.dataset.fieldError];
                if (message) {
                    field.textContent = t(message);
                    form.elements.namedItem(field.dataset.fieldError)?.setAttribute("aria-invalid", "true");
                }
            }
            announce(form, false);
        } catch {
            error.textContent = t("Could not reach the server. Try again.");
            error.hidden = false;
            announce(form, false);
        }
        form.removeAttribute("aria-busy");
        submit.disabled = false;
        submit.textContent = label;
    });
}
