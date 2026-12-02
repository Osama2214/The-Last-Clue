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
        if (button.dataset.validate) {
            validate(button);
            return;
        }
        const body = button.dataset.body ? JSON.parse(button.dataset.body) : undefined;
        send(button.dataset.method || "POST", button.dataset.url, body, null, button);
    });

    // Validation results are kept for one reload so the issue codes show next to the refreshed grid.
    const issuesKey = "lastclue.validation.";

    function storeIssues(versionId, report) {
        const lines = [];
        (report.familyIssues || []).forEach(code => lines.push("Family: " + code));
        (report.variantIssues || []).forEach(item =>
            lines.push(item.playerCount + " players / " + item.language + ": " + item.codes.join(", ")));
        try {
            if (lines.length) sessionStorage.setItem(issuesKey + versionId, JSON.stringify(lines));
            else sessionStorage.removeItem(issuesKey + versionId);
        } catch (_) { /* storage unavailable */ }
    }

    document.querySelectorAll("[data-validation-issues]").forEach(box => {
        let lines = null;
        try {
            const key = issuesKey + box.dataset.validationIssues;
            lines = JSON.parse(sessionStorage.getItem(key) || "null");
            sessionStorage.removeItem(key);
        } catch (_) { /* storage unavailable */ }
        if (!lines || !lines.length) return;
        const title = document.createElement("strong");
        title.textContent = "Validation found problems:";
        const list = document.createElement("ul");
        list.className = "mb-0";
        lines.forEach(line => {
            const item = document.createElement("li");
            item.textContent = line;
            list.append(item);
        });
        box.replaceChildren(title, list);
        box.hidden = false;
    });

    async function validate(button) {
        button.disabled = true;
        try {
            const response = await apiWrite(button.dataset.url, "POST");
            if (response.ok) {
                storeIssues(button.dataset.validate, await response.json());
                location.reload();
                return;
            }
            show(null, await errorMessage(response));
        } catch (_) {
            show(null, "The server could not be reached. Try again.");
        } finally {
            button.disabled = false;
        }
    }

    function clearFormErrors(form) {
        const formError = form.querySelector("[data-form-error]");
        if (formError) formError.hidden = true;
        form.querySelectorAll("[data-field-error]").forEach(error => { error.textContent = ""; });
        form.querySelectorAll("[aria-invalid]").forEach(input => input.removeAttribute("aria-invalid"));
    }

    function showFormErrors(form, message, fields) {
        show(form.querySelector("[data-form-error]"), message);
        let first = null;
        form.querySelectorAll("[data-field-error]").forEach(error => {
            const text = fields && fields[error.dataset.fieldError];
            if (!text) return;
            error.textContent = text;
            const input = form.elements.namedItem(error.dataset.fieldError);
            if (input) {
                input.setAttribute("aria-invalid", "true");
                first = first || input;
            }
        });
        if (first) first.focus();
    }

    async function submitJson(form, url, body) {
        const button = form.querySelector('button[type="submit"]');
        button.disabled = true;
        try {
            const response = await apiWrite(url, "POST", body);
            if (response.ok) {
                location.reload();
                return;
            }
            let problem = null;
            try { problem = await response.json(); } catch (_) { /* not JSON */ }
            const fields = Object.assign({}, problem && problem.fields);
            if (problem && problem.code === "DUPLICATE" && form.elements.namedItem("caseKey"))
                fields.caseKey = "This case key is already used.";
            showFormErrors(form, (problem && problem.message) || "The request failed (HTTP " + response.status + ").", fields);
        } catch (_) {
            showFormErrors(form, "The server could not be reached. Try again.", null);
        } finally {
            button.disabled = false;
        }
    }

    document.querySelectorAll("form[data-admin-create]").forEach(form => {
        form.addEventListener("submit", event => {
            event.preventDefault();
            clearFormErrors(form);
            const body = Object.fromEntries(new FormData(form));
            submitJson(form, form.dataset.adminCreate, body);
        });
    });

    document.querySelectorAll("form[data-admin-version]").forEach(form => {
        form.addEventListener("submit", async event => {
            event.preventDefault();
            clearFormErrors(form);
            const files = Array.from(form.querySelector('input[type="file"]').files || []);
            if (files.length > 10) {
                showFormErrors(form, "Choose at most 10 case files.", null);
                return;
            }
            const variants = [];
            for (const file of files) {
                const text = await file.text();
                let payload;
                try {
                    payload = JSON.parse(text);
                } catch (_) {
                    showFormErrors(form, file.name + " is not valid JSON.", null);
                    return;
                }
                if (!payload || typeof payload.playerCount !== "number" || typeof payload.language !== "string") {
                    showFormErrors(form, file.name + " needs a numeric playerCount and a language.", null);
                    return;
                }
                variants.push({ playerCount: payload.playerCount, language: payload.language, payloadJson: text });
            }
            submitJson(form, form.dataset.adminVersion, { variants });
        });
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
    if (settingsForm) wireSettings(settingsForm);

    function setPath(target, path, value) {
        const parts = path.split(".");
        let node = target;
        for (const part of parts.slice(0, -1)) node = node[part] = node[part] || {};
        node[parts[parts.length - 1]] = value;
    }

    // Rows keep their field-error keys in step with their position, e.g. ranks[2].minPoints.
    function renumber(list) {
        list.querySelectorAll("[data-setting-row]").forEach((row, index) => {
            row.querySelectorAll("[data-item-error]").forEach(error => {
                error.dataset.fieldError = list.dataset.settingList + "[" + index + "]." + error.dataset.itemError;
            });
        });
    }

    function wireSettings(form) {
        const formError = form.querySelector("[data-form-error]");
        form.querySelectorAll("[data-setting-list]").forEach(renumber);

        form.addEventListener("click", event => {
            const add = event.target.closest("[data-add-row]");
            if (add) {
                const name = add.dataset.addRow;
                const list = form.querySelector('[data-setting-list="' + name + '"]');
                const template = form.querySelector('template[data-row-template="' + name + '"]');
                list.append(template.content.cloneNode(true));
                renumber(list);
                list.lastElementChild.querySelector("input")?.focus();
                return;
            }
            const remove = event.target.closest("[data-remove-row]");
            if (remove) {
                const list = remove.closest("[data-setting-list]");
                remove.closest("[data-setting-row]").remove();
                renumber(list);
            }
        });

        function clearErrors() {
            formError.hidden = true;
            form.querySelectorAll("[data-field-error]").forEach(error => { error.textContent = ""; });
            form.querySelectorAll("[aria-invalid]").forEach(input => input.removeAttribute("aria-invalid"));
        }

        function inputFor(error) {
            const cell = error.closest("td, div");
            return cell ? cell.querySelector("input, select") : null;
        }

        function showFieldErrors(fields) {
            let first = null;
            form.querySelectorAll("[data-field-error]").forEach(error => {
                const message = fields[error.dataset.fieldError];
                if (!message) return;
                error.textContent = message;
                const input = inputFor(error);
                if (input) {
                    input.setAttribute("aria-invalid", "true");
                    first = first || input;
                }
            });
            if (first) first.focus();
        }

        function readNumber(input, path, fields) {
            const text = input.value.trim();
            if (!/^-?\d+$/.test(text)) {
                fields[path] = "Enter a whole number.";
                return null;
            }
            return Number(text);
        }

        function collect(fields) {
            const values = {};
            form.querySelectorAll("[data-setting]").forEach(input => {
                setPath(values, input.dataset.setting, readNumber(input, input.dataset.setting, fields));
            });
            form.querySelectorAll("[data-setting-list]").forEach(list => {
                const items = [];
                list.querySelectorAll("[data-setting-row]").forEach((row, index) => {
                    const item = {};
                    row.querySelectorAll("[data-item]").forEach(input => {
                        const path = list.dataset.settingList + "[" + index + "]." + input.dataset.item;
                        const value = input.hasAttribute("data-number") ? readNumber(input, path, fields) : input.value.trim();
                        setPath(item, input.dataset.item, value);
                    });
                    items.push(item);
                });
                values[list.dataset.settingList] = items;
            });
            return values;
        }

        form.addEventListener("submit", async event => {
            event.preventDefault();
            clearErrors();
            const fields = {};
            const values = collect(fields);
            if (Object.keys(fields).length > 0) {
                show(formError, "Fix the highlighted fields.");
                showFieldErrors(fields);
                return;
            }

            const button = form.querySelector('button[type="submit"]');
            button.disabled = true;
            try {
                const response = await apiWrite("/api/v1/admin/settings", "PUT", values);
                if (response.ok) {
                    location.reload();
                    return;
                }
                let body = null;
                try { body = await response.json(); } catch (_) { /* not JSON */ }
                show(formError, (body && body.message) || "The settings could not be saved (HTTP " + response.status + ").");
                if (body && body.fields) showFieldErrors(body.fields);
            } catch (_) {
                show(formError, "The server could not be reached. Try again.");
            } finally {
                button.disabled = false;
            }
        });
    }
})();
