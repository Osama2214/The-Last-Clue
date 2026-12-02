"use strict";

// Only same-site paths are followed, so a crafted ReturnUrl cannot send players to another site.
function localReturnUrl() {
    const value = new URLSearchParams(location.search).get("ReturnUrl");
    return value && value.startsWith("/") && !value.startsWith("//") && !value.startsWith("/\\") ? value : null;
}

for (const form of document.querySelectorAll("[data-auth-form]")) {
    form.addEventListener("submit", async event => {
        event.preventDefault();
        const action = form.dataset.authForm;
        const submit = form.querySelector('button[type="submit"]');
        const error = form.querySelector("[data-form-error]") || document.querySelector("[data-global-error]");
        const fields = form.querySelectorAll("[data-field-error]");
        const body = action === "logout" ? undefined : Object.fromEntries(new FormData(form));
        error.hidden = true;
        submit.disabled = true;
        form.setAttribute("aria-busy", "true");
        for (const field of fields) {
            field.textContent = "";
            form.elements.namedItem(field.dataset.fieldError)?.removeAttribute("aria-invalid");
        }

        try {
            const response = await apiWrite("/api/v1/auth/" + action, "POST", body);
            if (response.ok) {
                const returnUrl = localReturnUrl();
                if (action === "register")
                    location.assign("/Account/Login" + (returnUrl ? "?ReturnUrl=" + encodeURIComponent(returnUrl) : ""));
                else
                    location.assign(returnUrl || "/");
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
        } catch {
            error.textContent = t("Could not reach the server. Try again.");
            error.hidden = false;
        } finally {
            form.removeAttribute("aria-busy");
            submit.disabled = false;
        }
    });
}
