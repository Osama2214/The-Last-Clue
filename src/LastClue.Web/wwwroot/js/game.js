"use strict";

const gameRoot = document.querySelector("[data-testid='game']");
const gameId = gameRoot?.dataset.gameId;
const currentUserId = gameRoot?.dataset.userId;

const roundLabel = document.querySelector("[data-testid='game-round']");
const phaseLabel = document.querySelector("[data-testid='game-phase']");
const timerLabel = document.querySelector("[data-testid='game-timer']");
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
const actionsPanel = document.querySelector("[data-testid='actions']");
const actionsPlaceholder = document.querySelector("[data-testid='actions-placeholder']");

let state = null;
let lastVersion = 0;
let deadlineAt = 0;
let timerHandle = null;
let pollHandle = null;
let loading = false;
let hub = null;

function setStatus(message) {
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

function playerName(userId) {
    const player = (state?.publicPlayers || []).find(item => item.userId === userId);
    return player?.name || player?.characterKey || userId;
}

function textElement(tag, className, text) {
    const element = document.createElement(tag);
    if (className) element.className = className;
    if (text !== undefined) element.textContent = text;
    return element;
}

function renderClueList(target, clues) {
    if (!target) return;
    target.replaceChildren(...(clues || []).map(clue => {
        const item = document.createElement("li");
        item.className = "game__clue";
        const round = textElement("span", "game__clue-round", "Round " + clue.round);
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
        if (player.isDetective) badges.appendChild(textElement("span", "game__badge game__badge--detective", "Detective"));
        if (player.isArrested) badges.appendChild(textElement("span", "game__badge game__badge--arrested", "Arrested"));
        if (player.isRevealedInnocent) badges.appendChild(textElement("span", "game__badge game__badge--innocent", "Revealed innocent"));
        if (!player.isActive) badges.appendChild(textElement("span", "game__badge game__badge--inactive", "Inactive"));
        if (player.characterKey) badges.appendChild(textElement("span", "game__badge", player.characterKey));

        item.appendChild(name);
        item.appendChild(badges);
        return item;
    }));
}

function renderStatements(statements) {
    if (!publicStatements) return;
    publicStatements.replaceChildren(...(statements || []).map(statement => {
        const item = document.createElement("li");
        item.className = "game__entry";
        const author = textElement("strong", null, playerName(statement.authorUserId));
        author.dir = "auto";
        const text = textElement("span", "game__entry-text", statement.text);
        text.dir = "auto";
        item.appendChild(author);
        item.appendChild(textElement("span", "game__entry-round", "Round " + statement.round));
        item.appendChild(text);
        return item;
    }));
}

function renderQuestions(questions) {
    if (!publicQuestions) return;
    publicQuestions.replaceChildren(...(questions || []).map(question => {
        const item = document.createElement("li");
        item.className = "game__entry";
        const detective = textElement("strong", null, playerName(question.detectiveUserId));
        detective.dir = "auto";
        const target = textElement("span", "game__entry-target", " asked " + playerName(question.targetUserId) + ": ");
        target.dir = "auto";
        const text = textElement("span", "game__entry-text", question.text);
        text.dir = "auto";
        item.appendChild(detective);
        item.appendChild(target);
        item.appendChild(textElement("span", "game__entry-round", "Round " + question.round));
        item.appendChild(text);
        if (question.answeredAt) {
            const answer = textElement("p", "game__answer", "Answer: " + (question.answerText || ""));
            answer.dir = "auto";
            item.appendChild(answer);
        }
        return item;
    }));
}

function formatRemaining() {
    if (!deadlineAt) return "--:--";
    const remaining = Math.max(0, deadlineAt - Date.now());
    const totalSeconds = Math.ceil(remaining / 1000);
    const minutes = Math.floor(totalSeconds / 60);
    const seconds = totalSeconds % 60;
    return String(minutes).padStart(2, "0") + ":" + String(seconds).padStart(2, "0");
}

function updateTimer() {
    if (!timerLabel) return;
    if (state?.isPaused) {
        timerLabel.textContent = "Paused";
        return;
    }
    timerLabel.textContent = formatRemaining();
}

function startTimer() {
    if (timerHandle) clearInterval(timerHandle);
    updateTimer();
    timerHandle = setInterval(updateTimer, 1000);
}

function renderPrivate(view) {
    if (!privatePanel) return;
    if (!view) {
        if (privateRole) privateRole.textContent = "";
        if (privateCharacter) privateCharacter.textContent = "";
        if (privateScript) privateScript.textContent = "Your private panel opens when the case is ready.";
        renderClueList(privateClues, []);
        return;
    }

    if (privateRole) privateRole.textContent = view.role || "";
    if (privateCharacter) privateCharacter.textContent = view.characterKey ? "as " + view.characterKey : "";
    if (privateScript) privateScript.textContent = view.script || "";
    renderClueList(privateClues, view.clues || []);
}

function render(nextState) {
    if (!nextState) return;
    if (nextState.stateVersion && nextState.stateVersion < lastVersion) return;
    lastVersion = nextState.stateVersion || lastVersion;
    state = nextState;
    clearError();

    if (roundLabel) roundLabel.textContent = "Round " + (state.round || 1);
    if (phaseLabel) phaseLabel.textContent = state.phase || "";
    if (briefingLabel) briefingLabel.textContent = state.briefing || "";

    if (state.status === "Starting") {
        setStatus("Preparing the case…");
        renderPrivate(null);
        renderPlayers([]);
        renderClueList(publicClues, []);
        renderStatements([]);
        renderQuestions([]);
        if (actionsPlaceholder) actionsPlaceholder.textContent = "Actions open when the case is ready.";
        schedulePoll(1000);
        return;
    }

    if (state.status === "Cancelled") {
        setStatus("The game was cancelled. No points were awarded.");
        if (actionsPlaceholder) actionsPlaceholder.textContent = "This game did not start.";
        renderPrivate(null);
        renderPlayers(state.publicPlayers || []);
        renderClueList(publicClues, state.publicClues || []);
        return;
    }

    if (state.status === "Completed") {
        setStatus("The game has ended.");
        if (actionsPlaceholder) actionsPlaceholder.textContent = "The result is being prepared.";
    } else {
        setStatus("");
    }

    renderPrivate(state.myPrivateView || null);
    renderPlayers(state.publicPlayers || []);
    renderClueList(publicClues, state.publicClues || []);
    renderStatements(state.statements || []);
    renderQuestions(state.questions || []);

    if (actionsPlaceholder) {
        actionsPlaceholder.textContent = state.status === "Active"
            ? "Actions for this phase arrive with the gameplay task."
            : "Actions are closed.";
    }

    const serverUtc = Date.parse(state.serverUtc);
    const phaseEndsAt = Date.parse(state.phaseEndsAt);
    deadlineAt = Number.isFinite(serverUtc) && Number.isFinite(phaseEndsAt)
        ? Date.now() + (phaseEndsAt - serverUtc)
        : 0;
    startTimer();
    schedulePoll(5000);
}

function schedulePoll(delay) {
    if (pollHandle) clearTimeout(pollHandle);
    pollHandle = setTimeout(loadState, delay);
}

async function loadState() {
    if (!gameId || loading) return;
    loading = true;
    try {
        const nextState = await apiRead("/api/v1/games/" + gameId + "/state");
        render(nextState);
    } catch (error) {
        if (error?.status === 404) {
            setStatus("This game is not available.");
            showError("This game is not available, or you are no longer a member.");
            if (actionsPlaceholder) actionsPlaceholder.textContent = "Return to the home page to find your next room.";
            return;
        }
        showError("Could not load the game state. Retrying…");
        schedulePoll(2000);
    } finally {
        loading = false;
    }
}

async function connectHub() {
    if (!gameId || typeof createGameConnection !== "function") return;
    hub = createGameConnection();
    if (hubLabel) hubLabel.textContent = "Connecting…";

    hub.onReconnecting(() => {
        if (hubLabel) hubLabel.textContent = "Reconnecting…";
    });
    hub.onReconnected(async () => {
        if (hubLabel) hubLabel.textContent = "Live";
        await loadState();
    });
    hub.onClose(() => {
        if (hubLabel) hubLabel.textContent = "Offline";
    });

    const reload = envelope => {
        if (envelope?.gameId && envelope.gameId !== gameId) return;
        loadState();
    };
    hub.on("StateChanged", reload);
    hub.on("PrivateViewChanged", reload);
    hub.on("GameStarted", reload);
    hub.on("PhaseChanged", reload);
    hub.on("GameCancelled", reload);
    hub.on("GameEnded", reload);

    try {
        await hub.start();
        await hub.joinGame(gameId);
        if (hubLabel) hubLabel.textContent = "Live";
    } catch {
        if (hubLabel) hubLabel.textContent = "Offline";
    }
}

if (gameId) {
    loadState();
    connectHub();
}
