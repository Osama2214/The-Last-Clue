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
const investigationHost = document.querySelector("[data-testid='investigation']");
const investigationLog = document.querySelector("[data-testid='investigation-log']");
const investigationLogTitle = document.querySelector("[data-testid='investigation-log-title']");
const incidentsList = document.querySelector("[data-testid='incidents']");
const incidentsTitle = document.querySelector("[data-testid='incidents-title']");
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
        control.disabled = disabled || control.dataset.locked === "1";
    });
    if (investigationHost) {
        investigationHost.querySelectorAll("button, input, select, textarea").forEach(control => {
            control.disabled = disabled || control.dataset.locked === "1";
        });
    }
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
    return player ? (player.name || characterLabel(player) || player.userId) : (userId || t("a player"));
}

// The case's own name for a character (in the room's language); the key only when the case has none.
function characterLabel(source) {
    return source?.characterName || source?.characterKey || "";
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
        body.dir = "auto";
        item.appendChild(round);
        item.appendChild(body);
        if (isNewClue(clue.key)) {
            item.classList.add("game__clue--new");
            item.appendChild(textElement("span", "game__clue-stamp", t("New clue")));
        }
        const inv = state?.investigation;
        if (inv && (inv.disputed || []).includes(clue.key)) {
            item.classList.add("game__clue--disputed");
            item.appendChild(textElement("span", "game__clue-mark", t("Disputed")));
        } else if (inv && (inv.verified || []).includes(clue.key)) {
            item.appendChild(textElement("span", "game__clue-mark game__clue-mark--verified", t("Verified")));
        }
        return item;
    }));
}

// ---------- The big moments (drawn by game-moments.js) ----------
// The first state the page sees is the baseline: only what changes after it gets a moment.
const newClueUntil = new Map();
let momentsBaseline = null;
let caseClosing = false;

function isNewClue(key) {
    return Boolean(key) && (newClueUntil.get(key) || 0) > Date.now();
}

function clueKeys(nextState) {
    return [...(nextState.publicClues || []), ...(nextState.myPrivateView?.clues || [])]
        .map(clue => clue.key)
        .filter(Boolean);
}

function arrestKeys(nextState) {
    return (nextState.arrests || []).map(arrest => arrest.targetUserId + ":" + arrest.round);
}

// Runs before the lists are drawn, so a new clue carries its stamp the first time it shows.
function noteNewClues(nextState) {
    if (!momentsBaseline || nextState.status !== "Active") return 0;
    const fresh = clueKeys(nextState).filter(key => !momentsBaseline.clues.has(key));
    fresh.forEach(key => {
        momentsBaseline.clues.add(key);
        newClueUntil.set(key, Date.now() + 20000);
    });
    return fresh.length;
}

function playMoments(nextState, freshClues) {
    if (typeof gameMoments === "undefined") return;
    if (nextState.status === "Completed") {
        closeCase();
        return;
    }
    if (nextState.status !== "Active") return;

    const phaseKey = (nextState.round || 1) + ":" + nextState.phase;
    if (!momentsBaseline) {
        momentsBaseline = {
            clues: new Set(clueKeys(nextState)),
            arrests: new Set(arrestKeys(nextState)),
            phase: phaseKey,
            trial: nextState.trial ? nextState.trial.round + ":" + nextState.trial.stage : "",
            incidents: new Set((nextState.incidents || []).map(incident => incident.key))
        };
        const seenKey = "lc-intro-" + gameId;
        let seen = false;
        try { seen = localStorage.getItem(seenKey) === "1"; } catch { /* private mode: show it */ }
        if (!seen) {
            try { localStorage.setItem(seenKey, "1"); } catch { /* ignore */ }
            gameMoments.intro(nextState, viewerPlayer()?.characterRole || "");
        }
        return;
    }

    const trial = nextState.trial;
    const trialKey = trial ? trial.round + ":" + trial.stage : "";
    const trialChanged = trialKey && trialKey !== momentsBaseline.trial;
    momentsBaseline.trial = trialKey;

    const arrest = (nextState.arrests || []).find(item => !momentsBaseline.arrests.has(item.targetUserId + ":" + item.round));
    arrestKeys(nextState).forEach(key => momentsBaseline.arrests.add(key));
    const phaseChanged = phaseKey !== momentsBaseline.phase;
    momentsBaseline.phase = phaseKey;
    const incident = (nextState.incidents || []).find(item => !momentsBaseline.incidents.has(item.key));
    (nextState.incidents || []).forEach(item => momentsBaseline.incidents.add(item.key));

    if (incident && !arrest && !gameMoments.isWaiting()) {
        // A random event outranks the phase card it arrived with.
        gameMoments.incident(incident.kind, t("Round {0}", nextState.round || 1) + " · " + t(nextState.phase),
            incidentTitle(incident), incidentLine(incident));
    } else if (arrest) {
        const player = (nextState.publicPlayers || []).find(item => item.userId === arrest.targetUserId);
        const tally = trial && trial.stage === "Closed" && trial.targetUserId === arrest.targetUserId
            ? t("The table voted {0} to {1}.", trial.guiltyVotes, trial.innocentVotes) : "";
        gameMoments.arrest(player || { name: playerName(arrest.targetUserId) }, arrest.isInnocentRevealed, tally);
    } else if (trialChanged && !gameMoments.isWaiting()) {
        const accused = (nextState.publicPlayers || []).find(item => item.userId === trial.targetUserId);
        if (trial.stage === "Discussion") {
            gameMoments.accusation(accused || { name: playerName(trial.targetUserId) }, (trial.evidence || []).length,
                trial.targetUserId === currentUserId);
        } else if (trial.stage === "Voting") {
            gameMoments.banner(t("Trial"), t("Vote now"),
                (trial.voterIds || []).includes(currentUserId) ? t("Guilty or not guilty? The majority decides.") : t("The table is voting."));
        } else if (trial.stage === "Closed" && !trial.guilty) {
            gameMoments.banner(t("Verdict"), t("Accusation rejected"),
                t("The table voted {0} to {1}. {2} walks free.", trial.guiltyVotes, trial.innocentVotes, playerName(trial.targetUserId)));
        }
    } else if (phaseChanged && !gameMoments.isWaiting()) {
        gameMoments.phase(nextState.round || 1, nextState.phase, nextState.myPrivateView?.role || "");
    }
    if (freshClues > 0) {
        gameMoments.toast(freshClues === 1 ? t("A new clue is on the table.") : t("{0} new clues.", freshClues));
    }
}

// The case closes: the clock stops, the stamp comes down, then the truth on the result page.
function closeCase() {
    if (caseClosing) return;
    caseClosing = true;
    if (timerHandle) clearInterval(timerHandle);
    if (pollHandle) clearTimeout(pollHandle);
    if (timerLabel) timerLabel.classList.add("is-paused");
    setGameplayDisabled(true);
    if (typeof gameMoments !== "undefined") gameMoments.closing();
    setTimeout(() => window.location.assign("/games/" + gameId + "/result"), 2800);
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

        item.appendChild(avatarElement(player.name, player.avatarSeed, "game__player-avatar"));
        item.appendChild(name);
        item.appendChild(badges);
        // The player's place in the story, under their own name.
        if (player.characterRole) {
            const story = textElement("span", "game__player-story", player.characterRole);
            story.dir = "auto";
            item.appendChild(story);
        }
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
            select.appendChild(new Option(player.name || characterLabel(player) || player.userId, player.userId));
        });

    const textLabel = textElement("label", "game__label", t("Question"));
    textLabel.htmlFor = "question-text";
    const textarea = document.createElement("textarea");
    textarea.id = "question-text";
    textarea.className = "game__textarea";
    textarea.maxLength = 300;
    textarea.required = true;
    textarea.dataset.testid = "question-text";

    const quota = textElement("p", "game__hint", t("{0} of 2 questions left this round.", remaining));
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
    customSelect(select);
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
            select.appendChild(new Option(player.name || characterLabel(player) || player.userId, player.userId));
        });

    // The evidence: up to three clues already on the table, shown to everyone at the trial.
    const evidence = document.createElement("fieldset");
    evidence.className = "game__evidence";
    evidence.appendChild(textElement("legend", "game__label", t("Attach evidence (up to 3 clues)")));
    const clues = (state.myPrivateView?.clues || []).length ? state.myPrivateView.clues : (state.publicClues || []);
    if (!clues.length) {
        evidence.appendChild(textElement("p", "game__hint", t("No clues yet: you can accuse without evidence.")));
    }
    const boxes = clues.map(clue => {
        const row = document.createElement("label");
        row.className = "game__evidence-item";
        const box = document.createElement("input");
        box.type = "checkbox";
        box.value = clue.key;
        const text = textElement("span", "game__evidence-text", clue.body);
        text.dir = "auto";
        row.appendChild(box);
        row.appendChild(text);
        // A doubted clue cannot back an accusation until a detective examines it.
        if ((state.investigation?.disputed || []).includes(clue.key)) {
            box.disabled = true;
            box.dataset.locked = "1";
            row.appendChild(textElement("span", "game__clue-mark", t("Disputed")));
        }
        evidence.appendChild(row);
        return box;
    });
    const limitEvidence = () => {
        const picked = boxes.filter(box => box.checked).length;
        boxes.forEach(box => { box.disabled = box.dataset.locked === "1" || (!box.checked && picked >= 3); });
    };
    boxes.forEach(box => box.addEventListener("change", limitEvidence));

    const reasonLabel = textElement("label", "game__label", t("Why this suspect? (optional)"));
    reasonLabel.htmlFor = "vote-reason";
    const reason = document.createElement("textarea");
    reason.id = "vote-reason";
    reason.className = "game__textarea game__textarea--short";
    reason.maxLength = 200;
    reason.dataset.testid = "vote-reason";

    const warning = textElement("p", "game__hint", t("Your accusation goes to trial: the suspect defends, then everyone votes."));
    const button = document.createElement("button");
    button.type = "submit";
    button.className = "game__button";
    button.dataset.testid = "vote-submit";
    button.textContent = t("Confirm accusation");

    form.appendChild(label);
    form.appendChild(select);
    form.appendChild(evidence);
    form.appendChild(reasonLabel);
    form.appendChild(reason);
    form.appendChild(warning);
    form.appendChild(button);
    customSelect(select);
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
                evidenceKeys: boxes.filter(box => box.checked).map(box => box.value),
                reason: reason.value.trim() || null,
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
        panel.appendChild(textElement("p", "game__hint", t("The trial opens in a moment.")));
    }
    panel.appendChild(textElement("p", "game__hint",
        t("{0} accusations left.", nextState.accusationsRemaining || 0)));
    return panel;
}

// The trial: who is accused and why, what was said, the vote, and the verdict.
function trialPanel(nextState) {
    const trial = nextState.trial;
    const player = viewerPlayer();
    const inPlay = Boolean(player && player.isActive && !player.isArrested);
    const isAccused = trial.targetUserId === currentUserId;
    const accused = (nextState.publicPlayers || []).find(item => item.userId === trial.targetUserId);

    const panel = document.createElement("section");
    panel.className = "game__trial";
    panel.dataset.testid = "trial-panel";
    panel.dataset.stage = trial.stage;

    const head = document.createElement("div");
    head.className = "game__trial-head";
    head.appendChild(avatarElement(accused?.name, accused?.avatarSeed, "game__trial-photo"));
    const who = document.createElement("div");
    who.appendChild(textElement("p", "game__trial-kicker", t("The accused")));
    const name = textElement("p", "game__trial-name", playerName(trial.targetUserId));
    name.dir = "auto";
    who.appendChild(name);
    head.appendChild(who);
    const stageLabel = { Discussion: t("Discussion"), Voting: t("Vote"), Closed: t("Verdict") }[trial.stage] || "";
    head.appendChild(textElement("span", "game__trial-stage", stageLabel));
    panel.appendChild(head);

    if (trial.reason) {
        const reason = textElement("p", "game__trial-reason", trial.reason);
        reason.dir = "auto";
        panel.appendChild(reason);
    }

    if ((trial.evidence || []).length) {
        panel.appendChild(textElement("p", "game__label", t("The evidence")));
        const list = document.createElement("ol");
        list.className = "game__trial-evidence";
        trial.evidence.forEach(clue => {
            const item = document.createElement("li");
            item.appendChild(textElement("span", "game__clue-round", t("Round {0}", clue.round)));
            const body = textElement("span", "game__clue-body", clue.body);
            body.dir = "auto";
            item.appendChild(body);
            list.appendChild(item);
        });
        panel.appendChild(list);
    } else {
        panel.appendChild(textElement("p", "game__hint", t("No evidence attached.")));
    }

    const notes = trial.notes || [];
    if (notes.length) {
        panel.appendChild(textElement("p", "game__label", t("What was said")));
        const list = document.createElement("ul");
        list.className = "game__trial-notes";
        notes.forEach(note => {
            const item = document.createElement("li");
            item.className = "game__trial-note" + (note.isDefense ? " game__trial-note--defense" : "");
            const author = textElement("span", "game__trial-author", playerName(note.authorUserId));
            author.dir = "auto";
            item.appendChild(author);
            if (note.isDefense) item.appendChild(textElement("span", "game__badge game__badge--defense", t("Defense")));
            const text = textElement("p", "game__trial-text", note.text);
            text.dir = "auto";
            item.appendChild(text);
            list.appendChild(item);
        });
        panel.appendChild(list);
    }

    const spoke = notes.some(note => note.authorUserId === currentUserId);
    if (trial.stage === "Discussion") {
        if (inPlay && !spoke) {
            panel.appendChild(trialNoteForm(isAccused));
        } else {
            panel.appendChild(textElement("p", "game__hint",
                isAccused ? t("Your defense is on the record.") : t("The vote opens when the discussion ends.")));
        }
    }

    if (trial.stage === "Voting") {
        const voters = trial.voterIds || [];
        const voted = trial.votedIds || [];
        panel.appendChild(textElement("p", "game__trial-progress",
            t("{0} of {1} have voted.", voted.filter(id => voters.includes(id)).length, voters.length)));
        if (voters.includes(currentUserId) && !voted.includes(currentUserId)) {
            panel.appendChild(trialBallotButtons());
        } else if (voted.includes(currentUserId)) {
            panel.appendChild(textElement("p", "game__hint", t("Your vote is in.")));
        } else if (isAccused) {
            panel.appendChild(textElement("p", "game__hint", t("The table is deciding your fate.")));
        } else if (viewerRole() === "Detective") {
            panel.appendChild(textElement("p", "game__hint", t("Your accusation counts as a guilty vote.")));
        }
    }

    if (trial.stage === "Closed") {
        const verdict = textElement("p", "game__trial-verdict" + (trial.guilty ? " is-guilty" : ""),
            trial.guilty
                ? t("Guilty, {0} to {1}: the accused is arrested.", trial.guiltyVotes, trial.innocentVotes)
                : t("Rejected, {0} to {1}: the accusation falls.", trial.guiltyVotes, trial.innocentVotes));
        panel.appendChild(verdict);
    }
    return panel;
}

function trialNoteForm(isAccused) {
    const form = document.createElement("form");
    form.className = "game__form";
    form.dataset.testid = "trial-note-form";
    const label = textElement("label", "game__label", isAccused ? t("Your defense") : t("Your note (one line)"));
    label.htmlFor = "trial-note";
    const textarea = document.createElement("textarea");
    textarea.id = "trial-note";
    textarea.className = "game__textarea game__textarea--short";
    textarea.maxLength = 200;
    textarea.required = true;
    const button = document.createElement("button");
    button.type = "submit";
    button.className = "game__button";
    button.textContent = isAccused ? t("Submit defense") : t("Post note");
    form.appendChild(label);
    form.appendChild(textarea);
    form.appendChild(button);
    form.addEventListener("submit", async event => {
        event.preventDefault();
        const text = textarea.value.trim();
        if (!text) return;
        await submitAction(
            "/api/v1/games/" + gameId + "/trial/notes",
            { text, round: state.round, expectedStateVersion: state.stateVersion },
            button,
            isAccused ? t("Defense submitted.") : t("Note posted."));
    });
    return form;
}

function trialBallotButtons() {
    const row = document.createElement("div");
    row.className = "game__trial-ballot";
    row.dataset.testid = "trial-ballot";
    const cast = guilty => async event => {
        row.querySelectorAll("button").forEach(button => { button.disabled = true; });
        await submitAction(
            "/api/v1/games/" + gameId + "/trial/ballots",
            { guilty, round: state.round, expectedStateVersion: state.stateVersion },
            event.currentTarget,
            t("Your vote is in."));
    };
    const guilty = textElement("button", "game__button", t("Guilty"));
    guilty.type = "button";
    guilty.addEventListener("click", cast(true));
    const innocent = textElement("button", "game__button game__button--ghost", t("Not guilty"));
    innocent.type = "button";
    innocent.addEventListener("click", cast(false));
    row.appendChild(guilty);
    row.appendChild(innocent);
    return row;
}

// ---------- Random events ----------
function incidentTitle(incident) {
    return {
        blackout: t("Blackout!"),
        witness: t("A new witness"),
        message: t("An anonymous note"),
        clue: t("A surprise clue")
    }[incident.kind] || "";
}

function incidentLine(incident) {
    if (incident.kind === "message") {
        return incident.text
            ? t("It reached you: {0}", incident.text)
            : t("{0} received an anonymous note. Ask them what it says.", playerName(incident.recipientUserId));
    }
    if (incident.kind === "blackout") {
        return (incident.text || "") + " " + t("The detectives lose one investigation move this round.");
    }
    return incident.text || "";
}

function renderIncidents(nextState) {
    if (!incidentsList) return;
    const incidents = nextState.incidents || [];
    incidentsList.hidden = !incidents.length;
    if (incidentsTitle) incidentsTitle.hidden = !incidents.length;
    incidentsList.replaceChildren(...incidents.slice().reverse().map(incident => {
        const item = document.createElement("li");
        item.className = "game__incident game__incident--" + incident.kind;
        item.appendChild(textElement("span", "game__incident-kind", incidentTitle(incident)));
        const text = textElement("p", "game__incident-text", incidentLine(incident));
        text.dir = "auto";
        item.appendChild(text);
        return item;
    }));
}

// ---------- Investigation, deception and abilities ----------
let lastInvestigationKey = "";
let investigationLogSeen = null;

function knownClues() {
    const all = [...(state?.publicClues || []), ...(state?.myPrivateView?.clues || [])];
    const byKey = new Map();
    all.forEach(clue => { if (clue.key && !byKey.has(clue.key)) byKey.set(clue.key, clue); });
    return byKey;
}

function clueSnippet(key) {
    const clue = knownClues().get(key);
    if (!clue) return t("a clue");
    const body = clue.body || "";
    return body.length > 70 ? body.slice(0, 68) + "…" : body;
}

function invSelect(id, placeholder, options, icon) {
    const select = document.createElement("select");
    select.id = id;
    select.dataset.icon = icon || "clue";
    select.className = "game__select";
    select.appendChild(new Option(placeholder, ""));
    options.forEach(([value, label]) => select.appendChild(new Option(label, value)));
    return select;
}

// One tool: a title, a line on what it does, its choosers and a button.
function invTool(title, hint, controls, buttonText, send, locked) {
    const form = document.createElement("form");
    form.className = "game__form game__inv-tool";
    form.appendChild(textElement("p", "game__inv-tool-title", title));
    form.appendChild(textElement("p", "game__hint", hint));
    controls.forEach(control => form.appendChild(control));
    const button = textElement("button", "game__button", buttonText);
    button.type = "submit";
    if (locked) {
        button.disabled = true;
        button.dataset.locked = "1";
    }
    form.appendChild(button);
    controls.filter(control => control.tagName === "SELECT").forEach(customSelect);
    form.addEventListener("submit", async event => {
        event.preventDefault();
        const body = send();
        if (!body) return;
        await submitAction(
            "/api/v1/games/" + gameId + "/investigations",
            Object.assign({ round: state.round, expectedStateVersion: state.stateVersion }, body),
            button,
            t("Done. Check your findings."));
    });
    return form;
}

function findingLine(finding) {
    const item = document.createElement("li");
    item.className = "game__inv-finding" + (finding.found ? " is-found" : "");
    let title;
    let empty;
    if (finding.kind === "examine") {
        title = t("Examined: {0}", clueSnippet(finding.subject));
        empty = t("Nothing more to find.");
    } else if (finding.kind === "link") {
        const [a, b] = (finding.subject || "").split("|");
        title = t("Linked: {0} + {1}", clueSnippet(a), clueSnippet(b));
        empty = t("These clues do not connect.");
    } else {
        title = t("The record at {0}", finding.subject);
        empty = t("The record is unclear at this time.");
    }
    const head = textElement("p", "game__inv-finding-title", title);
    head.dir = "auto";
    const text = textElement("p", "game__inv-finding-text", finding.found && finding.text ? finding.text : empty);
    text.dir = "auto";
    item.appendChild(head);
    item.appendChild(text);
    return item;
}

function findingsList(findings) {
    const wrap = document.createElement("div");
    if (!(findings || []).length) return wrap;
    wrap.appendChild(textElement("p", "game__label", t("Your findings")));
    const list = document.createElement("ul");
    list.className = "game__inv-findings";
    findings.slice().reverse().forEach(finding => list.appendChild(findingLine(finding)));
    wrap.appendChild(list);
    return wrap;
}

function detectiveTools(inv) {
    const wrap = document.createElement("div");
    wrap.className = "game__inv-tools";
    const left = inv.movesLeft || 0;
    wrap.appendChild(textElement("p", "game__inv-moves",
        left > 0 ? t("{0} of {1} moves left this round.", left, inv.movesPerRound || 2) : t("No moves left this round. More next round.")));
    const locked = left === 0;
    const clues = [...knownClues().values()].filter(clue => clue.audience !== "Character");
    const clueOptions = clues.map(clue => [clue.key, clueSnippet(clue.key)]);

    const examinable = inv.examinable || [];
    const examine = invSelect("inv-examine", t("Choose a clue"),
        clueOptions.filter(([key]) => examinable.includes(key)));
    wrap.appendChild(invTool(t("Examine a clue"), t("Look closer at one clue for a hidden detail. Examining a disputed clue clears it."),
        examinable.length ? [examine] : [textElement("p", "game__hint", t("Nothing left to examine yet."))],
        t("Examine"), () => examine.value ? { kind: "examine", clueKey: examine.value } : null,
        locked || !examinable.length));

    const first = invSelect("inv-link-a", t("Choose a clue"), clueOptions);
    const second = invSelect("inv-link-b", t("Choose a clue"), clueOptions);
    wrap.appendChild(invTool(t("Link two clues"), t("Put two clues side by side to find a contradiction."),
        clues.length >= 2 ? [first, second] : [textElement("p", "game__hint", t("You need two clues on the table."))],
        t("Link"), () => {
            if (!first.value || !second.value) return null;
            if (first.value === second.value) { showError(t("Pick two different clues.")); return null; }
            return { kind: "link", clueKey: first.value, secondClueKey: second.value };
        },
        locked || clues.length < 2));

    const times = inv.times || [];
    const time = invSelect("inv-time", t("Choose a time"), times.map(value => [value, value]), "time");
    wrap.appendChild(invTool(t("Check the timeline"), t("Ask the record what happened at one time. Some moments are unclear, and that says something too."),
        times.length ? [time] : [textElement("p", "game__hint", t("Every moment has been checked."))],
        t("Check"), () => time.value ? { kind: "timeline", time: time.value } : null,
        locked || !times.length));
    wrap.appendChild(findingsList(inv.findings));
    return wrap;
}

function criminalTools(inv) {
    const wrap = document.createElement("div");
    wrap.className = "game__inv-tools";
    wrap.appendChild(textElement("p", "game__label", t("Dirty tricks (once a game each)")));
    const disputed = inv.disputed || [];
    const verified = inv.verified || [];
    const doubtable = (state.publicClues || []).filter(clue => !disputed.includes(clue.key) && !verified.includes(clue.key));
    const doubt = invSelect("inv-doubt", t("Choose a clue"), doubtable.map(clue => [clue.key, clueSnippet(clue.key)]));
    wrap.appendChild(invTool(t("Cast doubt"),
        inv.doubtUsed ? t("You already cast your doubt.") : t("Mark one public clue as disputed, anonymously. It cannot be used as evidence until a detective examines it."),
        inv.doubtUsed || !doubtable.length ? [] : [doubt],
        t("Doubt this clue"), () => doubt.value ? { kind: "doubt", clueKey: doubt.value } : null,
        inv.doubtUsed || !doubtable.length));

    const suspects = (state.publicPlayers || []).filter(player =>
        player.isActive && !player.isArrested && !player.isDetective && player.userId !== currentUserId);
    const target = invSelect("inv-tip-target", t("Choose a suspect"),
        suspects.map(player => [player.userId, player.name || player.userId]), "suspect");
    const text = document.createElement("textarea");
    text.className = "game__textarea game__textarea--short";
    text.maxLength = 140;
    text.placeholder = t("Your tip (one line)");
    wrap.appendChild(invTool(t("Anonymous tip"),
        inv.tipUsed ? t("You already sent your tip.") : t("Point suspicion at someone else. Everyone sees it; no one sees who sent it."),
        inv.tipUsed ? [] : [target, text],
        t("Send tip"), () => {
            if (!target.value || !text.value.trim()) { showError(t("Choose a suspect and write the tip.")); return null; }
            return { kind: "tip", targetUserId: target.value, text: text.value.trim() };
        },
        inv.tipUsed || !suspects.length));
    return wrap;
}

function abilityTool(inv) {
    const ability = inv.ability;
    const wrap = document.createElement("div");
    wrap.className = "game__inv-tools";
    const hints = {
        examine: t("Once a game: read the hidden detail of one public clue. Only you see it."),
        timeline: t("Once a game: check what the record says at one time. Only you see it."),
        testify: t("Once a game: put one of your private clues on the table for everyone.")
    };
    let controls = [];
    let send = () => null;
    let empty = false;
    if (ability.kind === "examine") {
        const options = (inv.examinable || []).map(key => [key, clueSnippet(key)]);
        const select = invSelect("inv-ability", t("Choose a clue"), options);
        controls = options.length ? [select] : [textElement("p", "game__hint", t("No public clue yet."))];
        empty = !options.length;
        send = () => select.value ? { kind: "ability", clueKey: select.value } : null;
    } else if (ability.kind === "timeline") {
        const select = invSelect("inv-ability", t("Choose a time"), (inv.times || []).map(value => [value, value]), "time");
        controls = [select];
        send = () => select.value ? { kind: "ability", time: select.value } : null;
    } else {
        const own = (state.myPrivateView?.clues || []).filter(clue => clue.audience === "Character");
        const select = invSelect("inv-ability", t("Choose one of your clues"), own.map(clue => [clue.key, clueSnippet(clue.key)]));
        controls = own.length ? [select] : [textElement("p", "game__hint", t("You have no private clue yet."))];
        empty = !own.length;
        send = () => select.value ? { kind: "ability", clueKey: select.value } : null;
    }
    wrap.appendChild(invTool(t("Your ability: {0}", ability.name),
        ability.used ? t("Ability used.") : (hints[ability.kind] || ""),
        ability.used ? [] : controls,
        t("Use ability"), send, ability.used || empty));
    wrap.appendChild(findingsList(inv.findings));
    return wrap;
}

function logLine(entry) {
    const item = document.createElement("li");
    item.className = "game__inv-entry game__inv-entry--" + entry.kind;
    let text;
    switch (entry.kind) {
        case "examine": text = t("{0} examined a clue: {1}", playerName(entry.actorUserId), clueSnippet(entry.subject)); break;
        case "link": text = t("{0} linked two clues.", playerName(entry.actorUserId)); break;
        case "timeline": text = t("{0} checked the timeline at {1}.", playerName(entry.actorUserId), entry.subject); break;
        case "doubt": text = t("Someone cast doubt on a clue: {0}", clueSnippet(entry.subject)); break;
        case "tip": text = t("Anonymous tip about {0}: {1}", playerName(entry.targetUserId), entry.text || ""); break;
        default: text = t("{0} testified: {1}", playerName(entry.actorUserId), entry.text || ""); break;
    }
    const line = textElement("span", "", text);
    line.dir = "auto";
    item.appendChild(line);
    return item;
}

function renderInvestigationLog(inv) {
    if (!investigationLog) return;
    const log = inv?.log || [];
    investigationLog.hidden = !log.length;
    if (investigationLogTitle) investigationLogTitle.hidden = !log.length;
    investigationLog.replaceChildren(...log.slice().reverse().map(logLine));

    // The table hears about tips, doubts and testimony as they happen.
    const keys = log.map(entry => entry.kind + ":" + entry.at);
    if (investigationLogSeen === null) {
        investigationLogSeen = new Set(keys);
        return;
    }
    log.forEach((entry, index) => {
        if (investigationLogSeen.has(keys[index])) return;
        investigationLogSeen.add(keys[index]);
        if (typeof gameMoments === "undefined" || entry.actorUserId === currentUserId) return;
        if (entry.kind === "tip" || entry.kind === "doubt" || entry.kind.startsWith("ability-")) {
            gameMoments.toast(logLine(entry).textContent);
        }
    });
}

function renderInvestigation(nextState) {
    const inv = nextState.investigation;
    renderInvestigationLog(inv);
    if (!investigationHost) return;
    const role = viewerRole();
    const active = viewerIsActive();
    const open = Boolean(inv) && nextState.status === "Active" && nextState.phase !== "Briefing" && active;
    const key = JSON.stringify([open, nextState.round, role, inv, nextState.publicClues, nextState.myPrivateView?.clues,
        (nextState.publicPlayers || []).map(player => [player.userId, player.isActive, player.isArrested])]);
    if (key === lastInvestigationKey) return;
    lastInvestigationKey = key;

    const parts = [];
    if (open && role === "Detective") parts.push(detectiveTools(inv));
    if (open && role === "Criminal") parts.push(criminalTools(inv));
    if (open && inv.ability) parts.push(abilityTool(inv));
    investigationHost.hidden = !parts.length;
    if (!parts.length) {
        investigationHost.replaceChildren();
        return;
    }
    investigationHost.replaceChildren(
        textElement("h3", "game__sub-title", role === "Detective" ? t("Investigation") : t("Your moves")),
        ...parts);
    if (nextState.isPaused || hubReconnecting) setGameplayDisabled(true);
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
        JSON.stringify(nextState.myVote || null),
        JSON.stringify(nextState.trial || null)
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

    // Once an accusation is filed, the trial is the whole table's action.
    if (nextState.phase === "Accusation" && nextState.trial) {
        if (actionsPlaceholder) actionsPlaceholder.hidden = true;
        actionsHost.appendChild(trialPanel(nextState));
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

// The server's times are UTC. One that comes without a zone is read as UTC, not as the browser's local time.
function parseUtc(value) {
    if (typeof value !== "string" || !value) return NaN;
    return Date.parse(/(Z|[+-]\d\d:?\d\d)$/i.test(value) ? value : value + "Z");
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
    // A word, not digits, while paused: it drops the clock's monospace face.
    timerLabel.classList.toggle("is-paused", Boolean(state?.isPaused));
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
    if (privateCharacter) {
        privateCharacter.textContent = viewerPlayer()?.characterRole || "";
        privateCharacter.dir = "auto";
    }
    if (privateScript) {
        privateScript.textContent = view.script || "";
        privateScript.dir = "auto";
        // A detective has no script: no empty heading.
        privateScript.hidden = !view.script;
        if (privateScript.previousElementSibling) privateScript.previousElementSibling.hidden = !view.script;
    }
    renderClueList(privateClues, view.clues || []);
}

function render(nextState) {
    if (!nextState || caseClosing) return;
    if (nextState.stateVersion && nextState.stateVersion < lastVersion) return;
    lastVersion = nextState.stateVersion || lastVersion;
    state = nextState;
    clearError();

    const serverUtc = Date.parse(nextState.serverUtc);
    if (Number.isFinite(serverUtc)) {
        serverOffset = serverUtc - Date.now();
        monotonicOffset = serverUtc - performance.now();
    }
    const parsedDeadline = parseUtc(nextState.phaseEndsAt);
    deadlineAt = Number.isFinite(parsedDeadline) ? parsedDeadline : 0;

    if (roundLabel) roundLabel.textContent = t("Round {0}", state.round || 1);
    announcePhase(state);
    if (phaseLabel) phaseLabel.textContent = t(state.phase || "");
    if (briefingLabel) {
        briefingLabel.textContent = state.briefing || "";
        briefingLabel.dir = "auto";
    }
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

    const freshClues = noteNewClues(state);
    renderPrivate(state.myPrivateView || null);
    renderPlayers(state.publicPlayers || []);
    renderClueList(publicClues, state.publicClues || []);
    renderStatements(state.statements || []);
    renderQuestions(state.questions || []);
    renderActions(state, forceActionRender);
    renderInvestigation(state);
    renderIncidents(state);
    forceActionRender = false;
    playMoments(state, freshClues);
    if (caseClosing) return;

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
        closeCase();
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

// Leaving takes the player off the game page, to the home page. A game that has already ended
// (cancelled or completed) has nothing to leave, so the button just goes home.
function goHome() {
    window.location.assign("/");
}

async function leaveGame() {
    if (!leaveButton || leaveButton.disabled) return;
    if (state && state.status !== "Active" && state.status !== "Starting") {
        closeLeaveModal();
        goHome();
        return;
    }
    leaveButton.disabled = true;
    if (confirmLeaveButton) confirmLeaveButton.disabled = true;
    clearError();
    try {
        const response = await apiWrite("/api/v1/games/" + gameId + "/leave", "POST", {});
        closeLeaveModal();
        // 409: the game ended meanwhile, so there is nothing left to leave either.
        if (response.ok || response.status === 409) {
            setStatus(t("You left the game."));
            goHome();
            return;
        }

        leaveButton.disabled = false;
        if (confirmLeaveButton) confirmLeaveButton.disabled = false;
        showError(await readApiError(response));
    } catch {
        if (confirmLeaveButton) confirmLeaveButton.disabled = false;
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
