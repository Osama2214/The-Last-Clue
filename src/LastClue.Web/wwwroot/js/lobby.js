"use strict";

const lobbyRoot = document.querySelector("[data-testid='lobby']");
const roomId = lobbyRoot?.dataset.roomId;
const currentUserId = lobbyRoot?.dataset.userId;

const roomCode = document.querySelector("[data-testid='room-code']");
const roomLanguage = document.querySelector("[data-testid='room-language']");
const hubState = document.querySelector("[data-testid='hub-state']");
const startStatus = document.querySelector("[data-testid='start-status']");
const memberList = document.querySelector("[data-testid='member-list']");
const readyButton = document.querySelector("[data-testid='ready-btn']");
const leaveButton = document.querySelector("[data-testid='leave-btn']");
const startButton = document.querySelector("[data-testid='start-btn']");
const lobbyNotice = document.querySelector("[data-testid='lobby-notice']");
const lobbyError = document.querySelector("[data-testid='lobby-error']");

let room = null;
let lastVersion = 0;
let pendingGameId = null;
let startedAt = 0;
let inFlight = false;
let hub = null;
let pollTimer = null;
const seenEvents = new Set();

// The connection label carries the state as text and as data-state, so tests and styles do not depend on the language.
function showHubState(state) {
    if (!hubState) return;
    hubState.textContent = t({ connecting: "Connecting…", reconnecting: "Reconnecting…", live: "Live", offline: "Offline" }[state]);
    hubState.dataset.state = state;
}

function normalizeLobby(value) {
    const members = (value.members || []).map(member => ({
        userId: member.userId,
        name: member.name ?? member.displayName ?? "",
        avatarSeed: member.avatarSeed ?? "",
        isReady: Boolean(member.isReady),
        isConnected: Boolean(member.isConnected)
    }));
    return {
        roomId: value.roomId ?? roomId,
        // LobbyUpdated events carry no code or language, so keep the values already shown.
        code: value.code ?? room?.code ?? "",
        language: value.language ?? room?.language ?? "",
        hostUserId: value.hostUserId ?? value.host ?? null,
        stateVersion: value.stateVersion ?? value.version ?? 0,
        members
    };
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

const MAX_SEATS = 8;
const MIN_PLAYERS = 4;
const emptySeats = document.querySelector("[data-empty-seats]");
const seatCount = document.querySelector("[data-seat-count]");
const seatMeter = document.querySelector("[data-seat-meter]");
const pinUrl = "/img/pin-upright.webp";

// A pinned photo for each player: their picture as a print, their name on the paper, a gold
// "ready" stamp once they are ready, and a faded print while they are away.
function renderMember(member, hostUserId, index) {
    const item = document.createElement("li");
    item.className = "lobby-member";
    item.dataset.testid = "member";
    item.dataset.userId = member.userId;
    item.dataset.ready = member.isReady ? "true" : "false";
    item.dataset.connected = member.isConnected ? "true" : "false";
    item.dataset.host = member.userId === hostUserId ? "true" : "false";
    item.dataset.me = member.userId === currentUserId ? "true" : "false";
    item.style.setProperty("--tilt", [-2.5, 1.8, -1.2, 2.6, 1.4, -2.2, 2.1, -1.6][index % 8] + "deg");

    const photo = document.createElement("span");
    photo.className = "lobby-member__photo";
    const pin = document.createElement("img");
    pin.className = "lobby-member__pin";
    pin.src = pinUrl;
    pin.alt = "";
    pin.setAttribute("aria-hidden", "true");
    photo.appendChild(pin);
    photo.appendChild(avatarElement(member.name, member.avatarSeed, "lobby-member__avatar"));

    const stamp = document.createElement("span");
    stamp.className = "lobby-member__stamp";
    stamp.setAttribute("aria-hidden", "true");
    stamp.textContent = member.isReady ? t("Ready") : t("Not ready");
    photo.appendChild(stamp);

    const name = document.createElement("span");
    name.className = "lobby-member__name";
    name.dir = "auto";
    name.textContent = member.userId === currentUserId
        ? t("{0} (you)", member.name)
        : member.name;
    photo.appendChild(name);

    const badges = document.createElement("span");
    badges.className = "lobby-member__badges";

    if (member.userId === hostUserId) {
        const host = document.createElement("span");
        host.className = "lobby-badge lobby-badge--host";
        host.textContent = t("Host");
        badges.appendChild(host);
    }

    const ready = document.createElement("span");
    ready.className = "lobby-badge " + (member.isReady ? "lobby-badge--ready" : "lobby-badge--muted");
    ready.textContent = member.isReady ? t("Ready") : t("Not ready");
    badges.appendChild(ready);

    const connection = document.createElement("span");
    connection.className = "lobby-member__connection " + (member.isConnected ? "is-online" : "is-offline");
    connection.textContent = member.isConnected ? t("Connected") : t("Offline");
    badges.appendChild(connection);

    item.appendChild(photo);
    item.appendChild(badges);
    return item;
}

// Blank frames for the seats still free, and the count above them.
function renderSeats(count) {
    if (emptySeats) {
        const frames = [];
        for (let seat = count; seat < MAX_SEATS; seat++) {
            const frame = document.createElement("span");
            frame.className = "lobby-seat" + (seat < MIN_PLAYERS ? " is-needed" : "");
            frame.innerHTML = '<span class="lobby-seat__frame"><svg viewBox="0 0 24 24"><circle cx="12" cy="8" r="4"/><path d="M4 21c0-4.4 3.6-7 8-7s8 2.6 8 7"/></svg></span>';
            const label = document.createElement("span");
            label.className = "lobby-seat__label";
            label.textContent = t("Empty seat");
            frame.appendChild(label);
            frames.push(frame);
        }
        emptySeats.replaceChildren(...frames);
    }
    if (seatCount) seatCount.textContent = count + " / " + MAX_SEATS;
    if (seatMeter) {
        const dots = [];
        for (let seat = 0; seat < MAX_SEATS; seat++) {
            const dot = document.createElement("span");
            dot.className = "lobby__seat" + (seat < count ? " is-taken" : "") + (seat === MIN_PLAYERS - 1 ? " is-minimum" : "");
            dots.push(dot);
        }
        seatMeter.replaceChildren(...dots);
    }
}

function startMessage(value, isHost) {
    if (!isHost) return t("Waiting for the host to start.");
    if (value.members.length < 4) return t("{0} of at least 4 players are in the room.", value.members.length);
    if (value.members.length > 8) return t("The room has more than 8 players.");
    if (value.members.some(member => !member.isConnected)) return t("Waiting for every player to reconnect.");
    if (value.members.some(member => !member.isReady)) return t("Waiting for every player to mark ready.");
    return t("Everyone is ready. Start when you are.");
}

function renderRoom(value) {
    room = normalizeLobby(value);
    lastVersion = Math.max(lastVersion, room.stateVersion);

    if (roomCode) roomCode.textContent = room.code;
    if (roomLanguage) roomLanguage.textContent = room.language === "ar" ? t("Arabic") : t("English");
    if (memberList) memberList.replaceChildren(...room.members.map((member, index) => renderMember(member, room.hostUserId, index)));
    renderSeats(room.members.length);

    const me = room.members.find(member => member.userId === currentUserId);
    const isHost = room.hostUserId === currentUserId;
    const canStart = room.members.length >= 4 && room.members.length <= 8
        && room.members.every(member => member.isReady && member.isConnected);

    const locked = inFlight || Boolean(pendingGameId);
    if (readyButton) {
        readyButton.disabled = locked || !me;
        const label = readyButton.querySelector("[data-label]") ?? readyButton;
        label.textContent = me?.isReady ? t("Not ready") : t("Ready");
        readyButton.setAttribute("aria-pressed", me?.isReady ? "true" : "false");
    }
    if (leaveButton) leaveButton.disabled = locked;
    if (startButton) {
        startButton.hidden = !isHost;
        startButton.disabled = locked || !canStart;
    }
    if (startStatus) startStatus.textContent = pendingGameId
        ? t("Preparing the case…")
        : startMessage(room, isHost);
}

function showError(message) {
    if (!lobbyError) return;
    lobbyError.textContent = message;
    lobbyError.hidden = false;
}

function clearError() {
    if (lobbyError) lobbyError.hidden = true;
}

function showNotice(message) {
    if (!lobbyNotice) return;
    lobbyNotice.textContent = message;
    lobbyNotice.hidden = false;
}

function setBusy(busy) {
    inFlight = busy;
    renderRoom(room || { members: [], hostUserId: null });
}

function navigateToGame(id) {
    const wait = startedAt ? Math.max(0, 1500 - (Date.now() - startedAt)) : 0;
    setTimeout(() => location.assign("/games/" + id), wait);
}

async function reloadRoom() {
    if (!roomId) return;
    try {
        const value = await apiRead("/api/v1/rooms/" + roomId);
        clearError();
        renderRoom(value);
    } catch (error) {
        if (error?.status === 404) {
            location.assign("/");
            return;
        }
        showError(t("Could not load the room. Try again."));
    }
}

async function toggleReady() {
    if (!room || inFlight) return;
    const me = room.members.find(member => member.userId === currentUserId);
    if (!me) return;
    setBusy(true);
    clearError();
    try {
        const response = await apiWrite("/api/v1/rooms/" + roomId + "/ready", "PUT", { isReady: !me.isReady });
        if (response.ok) {
            renderRoom(await response.json());
        } else {
            const problem = await response.json().catch(() => null);
            showError(apiMessage(problem, "Could not change readiness."));
            await reloadRoom();
        }
    } catch {
        showError(t("Could not reach the server. Try again."));
    } finally {
        setBusy(false);
    }
}

async function leaveRoom() {
    if (inFlight) return;
    setBusy(true);
    clearError();
    try {
        const response = await apiWrite("/api/v1/rooms/" + roomId + "/leave", "POST");
        if (response.ok || response.status === 204) {
            if (hub) await hub.stop();
            location.assign("/");
            return;
        }
        const problem = await response.json().catch(() => null);
        showError(apiMessage(problem, "Could not leave the room."));
    } catch {
        showError(t("Could not reach the server. Try again."));
    } finally {
        setBusy(false);
    }
}

async function pollGame() {
    if (!pendingGameId) return;
    try {
        const state = await apiRead("/api/v1/games/" + pendingGameId + "/state");
        if (state.status === "Active" || state.status === "Completed") {
            navigateToGame(pendingGameId);
            return;
        }
        if (state.status === "Cancelled") {
            pendingGameId = null;
            showNotice(t("The case could not be loaded. The room is back in the lobby."));
            await reloadRoom();
            return;
        }
    } catch (error) {
        if (error?.status === 404) {
            pendingGameId = null;
            await reloadRoom();
            return;
        }
    }
    pollTimer = setTimeout(pollGame, 1000);
}

async function startGame() {
    if (!room || inFlight) return;
    const me = room.members.find(member => member.userId === currentUserId);
    if (!me || room.hostUserId !== currentUserId) return;
    setBusy(true);
    if (startStatus) startStatus.textContent = t("Preparing the case…");
    clearError();
    try {
        const response = await apiWrite("/api/v1/rooms/" + roomId + "/start", "POST", undefined, {
            "Idempotency-Key": newIdempotencyKey()
        });
        if (response.status === 202) {
            const result = await response.json();
            pendingGameId = result.gameId;
            startedAt = Date.now();
            if (startStatus) startStatus.textContent = t("Preparing the case…");
            pollGame();
            return;
        }

        const problem = await response.json().catch(() => null);
        showError(apiMessage(problem, "Could not start the game."));
        await reloadRoom();
    } catch {
        showError(t("Could not reach the server. Try again."));
    } finally {
        setBusy(false);
    }
}

async function connectHub() {
    if (!roomId || typeof createGameConnection !== "function") return;
    hub = createGameConnection();
    showHubState("connecting");

    hub.onReconnecting(() => {
        showHubState("reconnecting");
    });
    hub.onReconnected(async () => {
        showHubState("live");
        await reloadRoom();
    });
    hub.onClose(() => {
        showHubState("offline");
    });

    hub.on("LobbyUpdated", envelope => {
        if (seenEvents.has(envelope.eventId)) return;
        seenEvents.add(envelope.eventId);
        const value = envelope.payload;
        if (!value || value.version <= lastVersion) return;
        renderRoom(value);
    });

    hub.on("RoomStarting", envelope => {
        if (seenEvents.has(envelope.eventId)) return;
        seenEvents.add(envelope.eventId);
        pendingGameId = envelope.payload?.gameId ?? pendingGameId;
        startedAt = startedAt || Date.now();
        if (startStatus) startStatus.textContent = t("Preparing the case…");
        setBusy(true);
        pollGame();
    });

    hub.on("GameStarted", envelope => {
        if (seenEvents.has(envelope.eventId)) return;
        seenEvents.add(envelope.eventId);
        if (envelope.payload?.gameId) navigateToGame(envelope.payload.gameId);
    });

    hub.on("StartupFailed", envelope => {
        if (seenEvents.has(envelope.eventId)) return;
        seenEvents.add(envelope.eventId);
        pendingGameId = null;
        startedAt = 0;
        setBusy(false);
        showNotice(t("The case could not be loaded. The room is back in the lobby."));
        reloadRoom();
    });

    try {
        await hub.start();
        await hub.joinRoom(roomId);
        showHubState("live");
    } catch {
        showHubState("offline");
    }
}

// Copies the room code to share it, and says so for a moment next to it.
const copyButton = document.querySelector("[data-copy-code]");
const copiedNote = document.querySelector("[data-copied]");
let copiedTimer = 0;
copyButton?.addEventListener("click", async () => {
    const code = room?.code || roomCode?.textContent?.trim();
    if (!code || !navigator.clipboard) return;
    try {
        await navigator.clipboard.writeText(code);
    } catch {
        return;
    }
    if (!copiedNote) return;
    copiedNote.textContent = t("Copied");
    copyButton.classList.add("is-copied");
    clearTimeout(copiedTimer);
    copiedTimer = setTimeout(() => { copiedNote.textContent = ""; copyButton.classList.remove("is-copied"); }, 1800);
});

readyButton?.addEventListener("click", toggleReady);
leaveButton?.addEventListener("click", leaveRoom);
startButton?.addEventListener("click", startGame);

if (roomId) {
    reloadRoom();
    connectHub();
    setInterval(() => {
        if (document.visibilityState === "visible" && !pendingGameId && !inFlight) reloadRoom();
    }, 5000);
}
