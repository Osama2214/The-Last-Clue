"use strict";

const homeError = document.querySelector("[data-testid='home-error']");

function showHomeError(message) {
    if (!homeError) return;
    homeError.textContent = message;
    homeError.hidden = false;
}

async function submitHome(button, path, body) {
    if (!button) return;
    button.disabled = true;
    if (homeError) homeError.hidden = true;
    try {
        const response = await apiWrite(path, "POST", body);
        if (response.ok) {
            const room = await response.json();
            location.assign("/rooms/" + room.roomId + "/lobby");
            return;
        }

        const problem = await response.json().catch(() => null);
        showHomeError(apiMessage(problem, "The request could not be completed."));
    } catch {
        showHomeError(t("Could not reach the server. Try again."));
    } finally {
        button.disabled = false;
    }
}

document.querySelector("[data-testid='create-submit']")?.addEventListener("click", event => {
    const language = document.querySelector("[data-testid='create-language']")?.value || "en";
    submitHome(event.currentTarget, "/api/v1/rooms", { language });
});

document.querySelector("[data-testid='join-submit']")?.addEventListener("click", event => {
    const code = document.querySelector("[data-testid='join-code']")?.value.trim() || "";
    submitHome(event.currentTarget, "/api/v1/rooms/join", { code });
});

document.querySelector("[data-testid='join-code']")?.addEventListener("input", event => {
    event.target.value = event.target.value.toUpperCase();
});

document.querySelector("[data-testid='signout-btn']")?.addEventListener("click", async event => {
    const button = event.currentTarget;
    button.disabled = true;
    try {
        const response = await apiWrite("/api/v1/auth/logout", "POST");
        if (response.ok) {
            location.assign("/");
            return;
        }
        showHomeError(t("Sign out failed. Try again."));
    } catch {
        showHomeError(t("Could not reach the server. Try again."));
    } finally {
        button.disabled = false;
    }
});

// Leave a waiting room straight from the home page, instead of opening the lobby only to press Leave there.
// The question is asked in the site's own dialog, not the browser's confirm box.
const leaveDialog = document.querySelector("[data-testid='home-leave-dialog']");
const leaveButton = document.querySelector("[data-testid='home-leave-btn']");

leaveButton?.addEventListener("click", () => leaveDialog?.showModal());
leaveDialog?.querySelector("[data-testid='home-leave-cancel']")?.addEventListener("click", () => leaveDialog.close());
leaveDialog?.addEventListener("click", event => {
    if (event.target === leaveDialog) leaveDialog.close();   // a click on the dimmed backdrop
});

leaveDialog?.querySelector("[data-testid='home-leave-confirm']")?.addEventListener("click", async event => {
    const button = event.currentTarget;
    button.disabled = true;
    if (homeError) homeError.hidden = true;
    try {
        const response = await apiWrite("/api/v1/rooms/" + leaveButton.dataset.roomId + "/leave", "POST");
        if (response.ok) {
            location.reload();
            return;
        }
        const problem = await response.json().catch(() => null);
        leaveDialog.close();
        showHomeError(apiMessage(problem, "Could not leave the room."));
    } catch {
        leaveDialog.close();
        showHomeError(t("Could not reach the server. Try again."));
    } finally {
        button.disabled = false;
    }
});

// The language picker's list is drawn by the page (custom-select.js), so it matches the case folders.
for (const select of document.querySelectorAll("select.home__select")) customSelect(select);
