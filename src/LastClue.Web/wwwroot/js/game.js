"use strict";

const gameRoot = document.querySelector("[data-testid='game']");
const gameId = gameRoot?.dataset.gameId;
const currentUserId = gameRoot?.dataset.userId;

const roundLabel = document.querySelector("[data-testid='game-round']");
const phaseLabel = document.querySelector("[data-testid='game-phase']");
const timerLabel = document.querySelector("[data-testid='game-timer']");
const accusationsLabel = document.querySelector("[data-testid='accusations-remaining']");
const hubLabel = document.querySelector("[data-testid='game-hub-state']");
const statusLabel = document.querySelector("[data-testid='game-status']");
const errorLabel = document.querySelector("[data-testid='game-error']");

const briefingLabel = document.querySelector("[data-testid='game-briefing']");
const privatePanel = document.querySelector("[data-testid='private-panel']");
const privateRole = document.querySelector("[data-testid='private-role']");
const privateCharacter = document.querySelector("[data-testid='private-character']");
const privateScript = document.querySelector("[data-testid='private-script']");
const privateClues = document.querySelector("[data-testid='private-clues']");
const publicPlayers = document.querySelector("[data-testid='public-players']");
const publicClues = document.querySelector("[data-testid='public-clues']");
const publicStatements = document.querySelector("[data-testid='public-statements']");
const publicQuestions = document.querySelector("[data-testid='public-questions']");
const actionsPlaceholder = document.querySelector("[data-testid='actions-placeholder']");
const actionsHost = document.querySelector("[data-testid='actions-host']");
const arrestBanner = document.querySelector("[data-testid='arrest-banner']");
const spectatorBadge = document.querySelector("[data-testid='spectator-badge']");
const reconnectBanner = document.querySelector("[data-testid='reconnect-banner']");
const leaveButton = document.querySelector("[data-testid='leave-button']");
const leaveModal = document.getElementById("leave-modal");
const cancelLeaveButton = document.querySelector("[data-testid='cancel-leave']");
const confirmLeaveButton = document.querySelector("[data-testid='confirm-leave']");

let state = null;
let lastVersion = 0;
let serverOffset = 0;
let monotonicOffset = 0;
let deadlineAt = 0;
let timerHandle = null;
let pollHandle = null;
let loading = false;
let pendingReload = false;
let forceActionRender = false;
let hub = null;
let hubReconnecting = false;
let lastStatus = "";
let statusMessage = "";
let lastActionsKey = "";
let lastStatementsJson = "";
let lastQuestionsJson = "";
const seenEvents = new Set();

// The connection label carries the state as text and as data-state, so tests and styles do not depend on the language.
function showHubState(state) {
    if (!hubLabel) return;
    hubLabel.textContent = t({ connecting: "Connecting…", reconnecting: "Reconnecting…", live: "Live", offline: "Offline" }[state]);
    hubLabel.dataset.state = state;
}

function setStatus(message) {
    statusMessage = message;
    if (statusLabel) statusLabel.textContent = message;
}

function showError(message) {
    if (!errorLabel) return;
    errorLabel.textContent = message;
    errorLabel.hidden = false;
}

function clearError() {
    if (errorLabel) errorLabel.hidden = true;
}

function updateReconnectBanner(nextState) {
    if (!reconnectBanner) return;
    const paused = Boolean(nextState?.isPaused) || hubReconnecting;
    reconnectBanner.hidden = !paused;
    reconnectBanner.textContent = paused ? t("Reconnecting… phase time paused.") : "";
    reconnectBanner.dataset.state = paused ? "paused" : "live";
}

function setGameplayDisabled(disabled) {
    const scope = actionsHost || document;
    scope.querySelectorAll("button, input, select, textarea").forEach(control => {
        control.disabled = disabled;
    });
    if (publicQuestions) {
        publicQuestions.querySelectorAll("button, input, select, textarea").forEach(control => {
            control.disabled = disabled;
        });
    }
}

// Screen readers hear each new phase once, without focus moving away from what the player is doing.
let announcedPhase = "";
function announcePhase(nextState) {
    const announcer = document.querySelector("[data-testid='game-announcer']");
    if (!announcer || nextState.status !== "Active" || !nextState.phase) return;
    const key = (nextState.round || 1) + ":" + nextState.phase;
    if (key === announcedPhase) return;
    announcedPhase = key;
    announcer.textContent = t("Round {0}: {1}", nextState.round || 1, t(nextState.phase));
}

function textElement(tag, className, text) {
    const element = document.createElement(tag);
    if (className) element.className = className;
    if (text !== undefined) element.textContent = text;
    return element;
}

function newIdempotencyKey() {
    if (window.crypto && typeof window.crypto.randomUUID === "function") {
        return window.crypto.randomUUID();
    }
    return "xxxxxxxx-xxxx-4xxx-yxxx-xxxxxxxxxxxx".replace(/[xy]/g, character => {
        const value = Math.floor(Math.random() * 16);
        return (character === "x" ? value : (value & 0x3) | 0x8).toString(16);
    });
}

function viewerPlayer() {
    return (state?.publicPlayers || []).find(player => player.userId === currentUserId) || null;
}

function viewerRole() {
    return state?.myPrivateView?.role || "";
}

function viewerIsActive() {
    const player = viewerPlayer();
    return Boolean(player && player.isActive && !player.isArrested);
}

function playerName(userId) {
    const player = (state?.publicPlayers || []).find(candidate => candidate.userId === userId);
    return player ? (player.name || player.characterKey || player.userId) : (userId || t("a player"));
}

function detectiveCount() {
    return (state?.publicPlayers || []).filter(player => player.isDetective).length;
}

function renderClueList(target, clues) {
    if (!target) return;
    target.replaceChildren(...(clues || []).map(clue => {
        const item = document.createElement("li");
        item.className = "game__clue";
        const round = textElement("span", "game__clue-round", t("Round {0}", clue.round));
        const body = textElement("span", "game__clue-body", clue.body);
        item.appendChild(round);
        item.appendChild(body);
        return item;
    }));
}

function renderPlayers(players) {
    if (!publicPlayers) return;
    publicPlayers.replaceChildren(...(players || []).map(player => {
        const item = document.createElement("li");
        item.className = "game__player";
        item.dataset.userId = player.userId;

        const name = textElement("span", "game__player-name", player.name || player.userId);
        name.dir = "auto";

        const badges = document.createElement("span");
        badges.className = "game__player-badges";
        if (player.isDetective) badges.appendChild(textElement("span", "game__badge game__badge--detective", t("Detective")));
        if (player.isArrested) badges.appendChild(textElement("span", "game__badge game__badge--arrested", t("Arrested")));
        if (player.isRevealedInnocent) badges.appendChild(textElement("span", "game__badge game__badge--innocent", t("Revealed innocent")));
        if (!player.isActive) badges.appendChild(textElement("span", "game__badge game__badge--inactive", t("Inactive")));
        if (player.characterKey) badges.appendChild(textElement("span", "game__badge", player.characterKey));

        item.appendChild(name);
        item.appendChild(badges);
        return item;
    }));
}

function renderArrests(arrests) {
    if (!arrestBanner) return;
    const latest = (arrests || []).slice().sort((a, b) => (b.round || 0) - (a.round || 0))[0];
    if (!latest) {
        arrestBanner.hidden = true;
        arrestBanner.textContent = "";
        return;
    }

    arrestBanner.hidden = false;
    arrestBanner.className = "game__arrest-banner"
        + (latest.isInnocentRevealed ? " game__arrest-banner--innocent" : " game__arrest-banner--criminal");
    arrestBanner.textContent = latest.isInnocentRevealed
        ? t("{0} was arrested and revealed innocent.", playerName(latest.targetUserId))
        : t("{0} was arrested.", playerName(latest.targetUserId));
}

function updateSpectatorBadge(nextState) {
    if (!spectatorBadge) return;
    const player = viewerPlayer();
    const spectator = Boolean(player && (!player.isActive || player.isArrested));
    spectatorBadge.hidden = !spectator;
    spectatorBadge.textContent = !spectator ? ""
        : player.isArrested ? t("Arrested: you can watch, your actions are closed")
        : t("Spectator: public board only");
    if (nextState && nextState.status !== "Active") spectatorBadge.hidden = true;
}

function renderStatements(statements) {
    if (!publicStatements) return;
    const json = JSON.stringify(statements || []);
    if (json === lastStatementsJson) return;
    lastStatementsJson = json;

    publicStatements.replaceChildren(...(statements || []).map(statement => {
        const item = document.createElement("li");
        item.className = "game__entry";
        const author = textElement("strong", null, statement.authorUserId === currentUserId
            ? t("You")
            : (state?.publicPlayers || []).find(player => player.userId === statement.authorUserId)?.name || statement.authorUserId);
        author.dir = "auto";
        const text = textElement("span", "game__entry-text", statement.text);
        text.dir = "auto";
        item.appendChild(author);
        item.appendChild(textElement("span", "game__entry-round", t("Round {0}", statement.round)));
        item.appendChild(text);
        return item;
    }));
}

function answerForm(question) {
    const form = document.createElement("form");
    form.className = "game__form game__form--answer";
    form.dataset.testid = "answer-form-" + question.id;

    const label = textElement("label", "game__label", t("Your answer"));
    label.htmlFor = "answer-" + question.id;

    const textarea = document.createElement("textarea");
    textarea.id = "answer-" + question.id;
    textarea.className = "game__textarea";
    textarea.maxLength = 1000;
    textarea.required = true;
    textarea.dataset.testid = "answer-text-" + question.id;

    const button = document.createElement("button");
    button.type = "submit";
    button.className = "game__button";
    button.dataset.testid = "answer-submit-" + question.id;
    button.textContent = t("Submit answer");

    form.appendChild(label);
    form.appendChild(textarea);
    form.appendChild(button);
    form.addEventListener("submit", async event => {
        event.preventDefault();
        const text = textarea.value.trim();
        if (!text) {
            showError(t("Write an answer before submitting."));
            return;
        }
        await submitAction(
            "/api/v1/games/" + gameId + "/questions/" + question.id + "/answer",
            {
                text,
                round: state.round,
                phase: state.phase,
                expectedStateVersion: state.stateVersion
            },
            button,
            t("Answer submitted."));
    });

    return form;
}

function renderQuestions(questions) {
    if (!publicQuestions) return;
    const json = JSON.stringify([questions || [], state?.phase, viewerIsActive(), Boolean(state?.isPaused), hubReconnecting]);
    if (json === lastQuestionsJson) return;
    lastQuestionsJson = json;

    publicQuestions.replaceChildren(...(questions || []).map(question => {
        const item = document.createElement("li");
        item.className = "game__entry";
        const detective = textElement("strong", null, (state?.publicPlayers || []).find(player => player.userId === question.detectiveUserId)?.name || question.detectiveUserId);
        detective.dir = "auto";
        const target = textElement("span", "game__entry-target", " " + t("asked {0}:", (state?.publicPlayers || []).find(player => player.userId === question.targetUserId)?.name || question.targetUserId) + " ");
        target.dir = "auto";
        const text = textElement("span", "game__entry-text", question.text);
        text.dir = "auto";
        item.appendChild(detective);
        item.appendChild(target);
        item.appendChild(textElement("span", "game__entry-round", t("Round {0}", question.round)));
        item.appendChild(text);

        if (question.isUnanswered) {
            item.appendChild(textElement("span", "game__badge game__badge--unanswered", t("Unanswered")));
        }

        if (question.answerText) {
            const answer = textElement("p", "game__answer", t("Answer: {0}", question.answerText));
            answer.dir = "auto";
            item.appendChild(answer);
        } else if (state?.phase === "Questioning" && question.targetUserId === currentUserId && viewerIsActive() && !state?.isPaused && !hubReconnecting) {
            item.appendChild(answerForm(question));
        }

        return item;
    }));
}

function statementForm() {
    const form = document.createElement("form");
    form.className = "game__form";
    form.dataset.testid = "statement-form";

    const label = textElement("label", "game__label", t("Your statement"));
    label.htmlFor = "statement-text";

    const textarea = document.createElement("textarea");
    textarea.id = "statement-text";
    textarea.className = "game__textarea";
    textarea.maxLength = 1000;
    textarea.required = true;
    textarea.dataset.testid = "statement-text";

    const hint = textElement("p", "game__hint", "0 / 1000");
    textarea.addEventListener("input", () => {
        hint.textContent = textarea.value.length + " / 1000";
    });

    const button = document.createElement("button");
    button.type = "submit";
    button.className = "game__button";
    button.dataset.testid = "statement-submit";
    button.textContent = t("Submit statement");

    form.appendChild(label);
    form.appendChild(textarea);
    form.appendChild(hint);
    form.appendChild(button);
    form.addEventListener("submit", async event => {
        event.preventDefault();
        const text = textarea.value.trim();
        if (!text) {
            showError(t("Write a statement before submitting."));
            return;
        }
        await submitAction(
            "/api/v1/games/" + gameId + "/statements",
            {
                text,
                round: state.round,
                phase: state.phase,
                expectedStateVersion: state.stateVersion
            },
            button,
            t("Statement submitted."));
    });

    return form;
}

function questionForm() {
    const asked = (state.questions || []).filter(question =>
        question.round === state.round && question.detectiveUserId === currentUserId).length;
    const remaining = Math.max(0, 2 - asked);
    if (remaining === 0) {
        return textElement("p", "game__placeholder", t("No questions left this round."));
    }

    const form = document.createElement("form");
    form.className = "game__form";
    form.dataset.testid = "question-form";

    const targetLabel = textElement("label", "game__label", t("Ask a suspect"));
    targetLabel.htmlFor = "question-target";
    const select = document.createElement("select");
    select.id = "question-target";
    select.className = "game__select";
    select.required = true;
    select.dataset.testid = "question-target";
    select.appendChild(new Option(t("Choose a suspect"), ""));
    (state.publicPlayers || [])
        .filter(player => player.isActive && !player.isArrested && !player.isDetective)
        .forEach(player => {
            select.appendChild(new Option(player.name || player.characterKey || player.userId, player.userId));
        });

    const textLabel = textElement("label", "game__label", t("Question"));
    textLabel.htmlFor = "question-text";
    const textarea = document.createElement("textarea");
    textarea.id = "question-text";
    textarea.className = "game__textarea";
    textarea.maxLength = 300;
    textarea.required = true;
    textarea.dataset.testid = "question-text";

    const quota = textElement("p", "game__hint", remaining + " of 2 questions left this round.");
    const button = document.createElement("button");
    button.type = "submit";
    button.className = "game__button";
    button.dataset.testid = "question-submit";
    button.textContent = t("Ask question");

    form.appendChild(targetLabel);
    form.appendChild(select);
    form.appendChild(textLabel);
    form.appendChild(textarea);
    form.appendChild(quota);
    form.appendChild(button);
    form.addEventListener("submit", async event => {
        event.preventDefault();
        const text = textarea.value.trim();
        if (!select.value) {
            showError(t("Choose a suspect for the question."));
            return;
        }
        if (!text) {
            showError(t("Write a question before submitting."));
            return;
        }
        await submitAction(
            "/api/v1/games/" + gameId + "/questions",
            {
                targetUserId: select.value,
                text,
                round: state.round,
                phase: state.phase,
                expectedStateVersion: state.stateVersion
            },
            button,
            t("Question asked."));
    });

    return form;
}

function voteForm() {
    const form = document.createElement("form");
    form.className = "game__form game__form--vote";
    form.dataset.testid = "vote-form";

    const label = textElement("label", "game__label", t("Accuse a suspect"));
    label.htmlFor = "vote-target";
    const select = document.createElement("select");
    select.id = "vote-target";
    select.className = "game__select";
    select.required = true;
    select.dataset.testid = "vote-target";
    select.appendChild(new Option(t("Choose a suspect"), ""));
    (state.publicPlayers || [])
        .filter(player => player.isActive && !player.isArrested && !player.isDetective)
        .forEach(player => {
            select.appendChild(new Option(player.name || player.characterKey || player.userId, player.userId));
        });

    const warning = textElement("p", "game__hint", t("Your vote is final and cannot be changed."));
    const button = document.createElement("button");
    button.type = "submit";
    button.className = "game__button";
    button.dataset.testid = "vote-submit";
    button.textContent = t("Confirm accusation");

    form.appendChild(label);
    form.appendChild(select);
    form.appendChild(warning);
    form.appendChild(button);
    form.addEventListener("submit", async event => {
        event.preventDefault();
        if (!select.value) {
            showError(t("Choose a suspect to accuse."));
            return;
        }
        await submitAction(
            "/api/v1/games/" + gameId + "/votes",
            {
                targetUserId: select.value,
                round: state.round,
                phase: state.phase,
                expectedStateVersion: state.stateVersion
            },
            button,
            t("Your vote is locked."));
    });

    return form;
}

function voteLockedPanel(nextState) {
    const panel = document.createElement("div");
    panel.className = "game__vote-locked";
    panel.dataset.testid = "vote-locked";

    const vote = nextState.myVote;
    const target = vote ? playerName(vote.targetUserId) : "";
    panel.appendChild(textElement("p", "game__vote-locked-title",
        vote ? t("Your vote is locked on {0}.", target) : t("Your vote is locked.")));
    if (detectiveCount() > 1) {
        panel.appendChild(textElement("p", "game__hint", t("Waiting for your partner's vote.")));
    } else {
        panel.appendChild(textElement("p", "game__hint", t("The arrest resolves when the phase ends.")));
    }
    panel.appendChild(textElement("p", "game__hint",
        t("{0} accusations left.", nextState.accusationsRemaining || 0)));
    return panel;
}

function renderActions(nextState, force) {
    if (!actionsHost) return;

    const player = viewerPlayer();
    const role = viewerRole();
    const active = Boolean(player && player.isActive && !player.isArrested);
    const key = [
        nextState.status,
        nextState.phase,
        nextState.round,
        role,
        active ? "active" : "inactive",
        nextState.isPaused ? "paused" : "live",
        hubReconnecting ? "reconnecting" : "connected",
        (nextState.questions || []).filter(question => question.targetUserId === currentUserId).length,
        JSON.stringify(nextState.myVote || null)
    ].join("|");

    if (!force && key === lastActionsKey) return;
    lastActionsKey = key;
    actionsHost.replaceChildren();

    if (nextState.status !== "Active" || nextState.isPaused || hubReconnecting) {
        if (actionsPlaceholder && nextState.status === "Active") {
            actionsPlaceholder.hidden = false;
            actionsPlaceholder.textContent = hubReconnecting && !nextState.isPaused
                ? t("Reconnecting. Actions are closed until the connection returns.")
                : t("Paused. Actions are closed while the phase time is frozen.");
        }
        setGameplayDisabled(true);
        return;
    }

    setGameplayDisabled(false);

    if (actionsPlaceholder) {
        actionsPlaceholder.hidden = false;
        actionsPlaceholder.textContent = t("No action for your role in this phase.");
    }

    if (nextState.phase === "Statements" && active && (role === "Innocent" || role === "Criminal")) {
        if (actionsPlaceholder) actionsPlaceholder.hidden = true;
        actionsHost.appendChild(statementForm());
        return;
    }

    if (nextState.phase === "Questioning" && active && role === "Detective") {
        if (actionsPlaceholder) actionsPlaceholder.hidden = true;
        actionsHost.appendChild(questionForm());
        return;
    }

    if (nextState.phase === "Accusation" && active && role === "Detective") {
        if (actionsPlaceholder) actionsPlaceholder.hidden = true;
        if (nextState.myVote) {
            actionsHost.appendChild(voteLockedPanel(nextState));
        } else if ((nextState.accusationsRemaining || 0) > 0) {
            actionsHost.appendChild(voteForm());
        } else if (actionsPlaceholder) {
            actionsPlaceholder.hidden = false;
            actionsPlaceholder.textContent = t("No accusations left this game.");
        }
        return;
    }

    if (nextState.phase === "Accusation" && !active && actionsPlaceholder) {
        actionsPlaceholder.hidden = false;
        actionsPlaceholder.textContent = t("Spectator: the public board stays visible, but actions are closed.");
        return;
    }

    if (actionsPlaceholder) {
        actionsPlaceholder.hidden = false;
        actionsPlaceholder.textContent = t("No action for your role in this phase.");
    }
}

async function readApiError(response) {
    try {
        const body = await response.json();
        return apiMessage(body, "The action was rejected.");
    } catch {
        return t("The action was rejected.");
    }
}

async function submitAction(path, body, button, successMessage) {
    if (!button) return;
    button.disabled = true;
    clearError();
    try {
        const response = await apiWrite(path, "POST", body, { "Idempotency-Key": newIdempotencyKey() });
        if (response.ok) {
            setStatus(successMessage);
            window.setTimeout(() => {
                if (statusMessage === successMessage) setStatus("");
            }, 5000);
            forceActionRender = true;
            await loadState();
            return;
        }

        const message = await readApiError(response);
        if (response.status === 409) {
            showError(t("The phase changed or the action was already submitted. Reloading the current state."));
            await loadState();
        } else {
            showError(message);
        }
    } catch {
        showError(t("Could not submit the action. Try again."));
    } finally {
        button.disabled = false;
    }
}

function currentServerTime() {
    return performance.now() + monotonicOffset;
}

function formatRemaining() {
    if (!deadlineAt) return "--:--";
    const remaining = Math.max(0, deadlineAt - currentServerTime());
    const totalSeconds = Math.ceil(remaining / 1000);
    const minutes = Math.floor(totalSeconds / 60);
    const seconds = totalSeconds % 60;
    return String(minutes).padStart(2, "0") + ":" + String(seconds).padStart(2, "0");
}

function updateTimer() {
    if (!timerLabel) return;
    if (state?.isPaused) {
        timerLabel.textContent = t("Paused");
        return;
    }
    timerLabel.textContent = formatRemaining();
}

function startTimer() {
    if (timerHandle) clearInterval(timerHandle);
    updateTimer();
    timerHandle = setInterval(updateTimer, 250);
}

function renderPrivate(view) {
    if (!privatePanel) return;
    if (!view) {
        if (privateRole) privateRole.textContent = "";
        if (privateCharacter) privateCharacter.textContent = "";
        if (privateScript) {
            privateScript.textContent = state?.status === "Active"
                ? t("Spectator view: public board only.")
                : t("Your private panel opens when the case is ready.");
        }
        renderClueList(privateClues, []);
        return;
    }

    if (privateRole) privateRole.textContent = t(view.role || "");
    if (privateCharacter) privateCharacter.textContent = view.characterKey ? t("as {0}", view.characterKey) : "";
    if (privateScript) privateScript.textContent = view.script || "";
    renderClueList(privateClues, view.clues || []);
}

function render(nextState) {
    if (!nextState) return;
    if (nextState.stateVersion && nextState.stateVersion < lastVersion) return;
    lastVersion = nextState.stateVersion || lastVersion;
    state = nextState;
    clearError();

    const serverUtc = Date.parse(nextState.serverUtc);
    if (Number.isFinite(serverUtc)) {
        serverOffset = serverUtc - Date.now();
        monotonicOffset = serverUtc - performance.now();
    }
    const parsedDeadline = Date.parse(nextState.phaseEndsAt);
    deadlineAt = Number.isFinite(parsedDeadline) ? parsedDeadline : 0;

    if (roundLabel) roundLabel.textContent = t("Round {0}", state.round || 1);
    announcePhase(state);
    if (phaseLabel) phaseLabel.textContent = t(state.phase || "");
    if (briefingLabel) briefingLabel.textContent = state.briefing || "";
    if (accusationsLabel) {
        accusationsLabel.textContent = state.status === "Active"
            ? t("{0} accusations left", state.accusationsRemaining)
            : "";
    }
    updateSpectatorBadge(state);
    updateReconnectBanner(state);
    renderArrests(state.arrests || []);

    if (state.status === "Starting") {
        setStatus(t("Preparing the case…"));
        renderPrivate(null);
        renderPlayers([]);
        renderClueList(publicClues, []);
        renderStatements([]);
        renderQuestions([]);
        if (actionsPlaceholder) actionsPlaceholder.textContent = t("Actions open when the case is ready.");
        schedulePoll(1000);
        return;
    }

    if (state.status === "Cancelled") {
        setStatus(t("The game was cancelled. No points were awarded."));
        if (actionsPlaceholder) actionsPlaceholder.textContent = t("This game did not start.");
        renderPrivate(null);
        renderPlayers(state.publicPlayers || []);
        renderClueList(publicClues, state.publicClues || []);
        return;
    }

    if (state.status !== lastStatus) {
        lastStatus = state.status;
        if (state.status === "Active")
            setStatus("");
    }

    if (state.status === "Completed") {
        setStatus(t("The game has ended."));
        if (actionsPlaceholder) actionsPlaceholder.textContent = t("The result is being prepared.");
    }

    renderPrivate(state.myPrivateView || null);
    renderPlayers(state.publicPlayers || []);
    renderClueList(publicClues, state.publicClues || []);
    renderStatements(state.statements || []);
    renderQuestions(state.questions || []);
    renderActions(state, forceActionRender);
    forceActionRender = false;

    startTimer();
    schedulePoll(5000);
}

function schedulePoll(delay) {
    if (pollHandle) clearTimeout(pollHandle);
    pollHandle = setTimeout(loadState, delay);
}

async function loadState() {
    if (!gameId) return;
    if (loading) {
        pendingReload = true;
        return;
    }
    loading = true;
    try {
        const nextState = await apiRead("/api/v1/games/" + gameId + "/state");
        render(nextState);
    } catch (error) {
        if (error?.status === 404) {
            setStatus(t("This game is not available."));
            showError(t("This game is not available, or you are no longer a member."));
            if (actionsPlaceholder) actionsPlaceholder.textContent = t("Return to the home page to find your next room.");
            return;
        }
        showError(t("Could not load the game state. Retrying…"));
        schedulePoll(2000);
    } finally {
        loading = false;
        if (pendingReload) {
            pendingReload = false;
            schedulePoll(0);
        }
    }
}

function handleEvent(envelope) {
    if (!envelope) return;
    if (envelope.eventId) {
        if (seenEvents.has(envelope.eventId)) return;
        seenEvents.add(envelope.eventId);
    }
    if (envelope.gameId && envelope.gameId !== gameId) return;

    const version = Number(envelope.stateVersion);
    if (Number.isFinite(version) && version < lastVersion) return;

    // A gap means a missed event; a normal event also reloads because payloads are summaries.
    loadState();
}

async function connectHub() {
    if (!gameId || typeof createGameConnection !== "function") return;
    hub = createGameConnection();
    showHubState("connecting");

    hub.onReconnecting(() => {
        hubReconnecting = true;
        showHubState("reconnecting");
        setGameplayDisabled(true);
        updateReconnectBanner(state);
    });
    hub.onReconnected(async () => {
        hubReconnecting = false;
        showHubState("live");
        await loadState();
        updateReconnectBanner(state);
    });
    hub.onClose(() => {
        hubReconnecting = true;
        showHubState("offline");
        setGameplayDisabled(true);
        updateReconnectBanner(state);
    });

    hub.on("StateChanged", handleEvent);
    hub.on("PhaseChanged", handleEvent);
    hub.on("PublicActionAdded", handleEvent);
    hub.on("ClueReleased", handleEvent);
    hub.on("PrivateViewChanged", handleEvent);
    hub.on("ConnectionStatusChanged", handleEvent);
    hub.on("GameStarted", handleEvent);
    hub.on("GameEnded", handleEvent);
    hub.on("GameCompleted", envelope => {
        if (!envelope || envelope.gameId !== gameId) return;
        window.location.assign("/games/" + gameId + "/result");
    });
    hub.on("GameCancelled", envelope => {
        if (!envelope || envelope.gameId !== gameId) return;
        window.location.assign("/games/" + gameId + "/result");
    });

    try {
        await hub.start();
        await hub.joinGame(gameId);
        showHubState("live");
    } catch {
        showHubState("offline");
    }
}

function closeLeaveModal() {
    if (leaveModal && window.bootstrap) {
        bootstrap.Modal.getOrCreateInstance(leaveModal).hide();
    }
}

async function leaveGame() {
    if (!leaveButton || leaveButton.disabled) return;
    leaveButton.disabled = true;
    clearError();
    try {
        const response = await apiWrite("/api/v1/games/" + gameId + "/leave", "POST", {});
        closeLeaveModal();
        if (response.ok) {
            setStatus(t("You left the game."));
            await loadState();
            return;
        }

        leaveButton.disabled = false;
        if (response.status === 409) {
            showError(t("The game has already ended. Reloading the current state."));
            await loadState();
        } else {
            showError(await readApiError(response));
        }
    } catch {
        leaveButton.disabled = false;
        showError(t("Could not leave the game. Try again."));
    }
}

if (leaveButton) {
    leaveButton.addEventListener("click", () => {
        if (leaveModal && window.bootstrap) {
            bootstrap.Modal.getOrCreateInstance(leaveModal).show();
        }
    });
}
if (cancelLeaveButton) cancelLeaveButton.addEventListener("click", closeLeaveModal);
if (confirmLeaveButton) confirmLeaveButton.addEventListener("click", leaveGame);

if (gameId) {
    loadState();
    connectHub();
}
