# Lobby UI — behavior notes for the UI guide (P1-T4-08)

These notes describe how the lobby behaves, why, and which rules come from the
design document. They are written for the project's UI guide.

## Pages and routes

| Page | Route | Access |
| --- | --- | --- |
| Home | `/` | Public; authenticated players see Resume **or** Create/Join |
| Lobby | `/rooms/{roomId}/lobby` | Signed-in players (room data itself is members-only via the API) |
| Game screen | `/games/{gameId}` (later task) | Linked from Start/Resume once it exists |

The lobby page is an empty shell rendered by the server; all room data is fetched
through `GET /api/v1/rooms/{roomId}`, which enforces membership (outsiders get
404 and the page shows a friendly error). This keeps room data out of page source
for non-members, per the security requirements.

## Realtime flow

1. **Seed.** `lobby.js` fetches `GET /api/v1/rooms/{roomId}` once and renders it.
   This seeds the room code, language, host, members, readiness, connection dots
   and the last seen `stateVersion`.
2. **Join the hub group.** The page connects to `/hubs/game` and invokes
   `JoinRoom(roomId)`. The hub validates room membership before adding the
   connection to the `room:{roomId}` group — clients cannot subscribe to rooms
   they are not in.
3. **Apply events.** Every lobby change (create, join, leave, ready toggle, host
   transfer, presence flip) publishes a `LobbyUpdated` event whose payload is a
   full lobby snapshot. The event arrives inside the envelope delivered by the
   P1-T4-06 dispatcher:
   `{ eventId, roomId, gameId, stateVersion, type, serverUtc, payload }`.

### Event handling rules (the three guarantees)

| Rule | Implementation |
| --- | --- |
| **Deduplicate by eventId** | Delivery is at-least-once; a bounded FIFO cache (500 ids) ignores repeats. |
| **Order by version** | One `LobbyUpdated` per `Rooms.StateVersion` increment, strictly increasing. Events older than or equal to the applied version are dropped; equal-version re-renders are idempotent. |
| **Version gap -> reload** | If `stateVersion` jumps by more than one, the snapshot payload is applied *and* an HTTP reload of the authorized state is triggered (refreshes code/status too). A thin or unknown payload also triggers a reload. |

### Resilience

- **Reconnect.** SignalR auto-reconnects; after every reconnect the page
  re-invokes `JoinRoom` (group membership is bound to the connection id) and
  reloads the room state, so anything missed while offline is healed. The header
  chip shows Live / Reconnecting / Offline at all times (NFR17: clear reconnect
  feedback).
- **Safety-net poll.** While the tab is visible, the page refetches the room state
  every 5 seconds. This covers room status transitions that publish no lobby event
  today (notably `Start`) and any environment where the dispatcher is disabled.
  The poll is version-guarded, so it never fights the event stream.
- **Own leave.** A member who leaves via HTTP stays in the SignalR group until
  their connection drops, so the leaving page stops its hub connection and
  ignores further events the moment its leave call succeeds, then returns Home.

## The lobby screen

**Room identity.** The six-character code is displayed prominently (with a
letter-spaced style for readability) plus the room language badge and the
connection chip.

**Member list.** One card per member, in join order, showing:
- avatar: rendered from `avatarSeed`; a failed avatar request falls back to the
  member's first grapheme (Arabic names included) — the same rule as the rest of
  the UI;
- display name (marked "(you)" for the current player, `dir="auto"` so Arabic
  names render correctly);
- a **Host** badge for the current host;
- a ready badge: **Ready** / **Not ready**;
- a connection dot + text: green **Connected** / red **Offline**, fed by the
  presence tracker (a second tab that does not change the member's connected
  status produces no event and no flicker).

**Ready toggle.** Sends `PUT /rooms/{roomId}/ready` with the desired value
(`{ isReady: true/false }`), disabled while the request is in flight. Membership
changes clear readiness for everyone — the UI simply renders what the next
snapshot says.

**Leave.** Sends the leave request, stops the hub connection, returns Home. A
departing host transfers hosting to the longest-present connected member; the
Host badge moves on every remaining client.

**Start — host only, four conditions.** The Start button is rendered only for the
host. It is enabled only when **all** of the following hold (the status line
always explains which condition is missing):

1. 4–8 members are in the room (the game's supported sizes),
2. every member is ready,
3. every member is connected,
4. the room is not already starting/active.

The server re-validates all of this in the start transaction — the UI gating is
presentation only.

**After Start.** The request carries an `Idempotency-Key` UUID. On 202 the lobby
shows "Preparing the case…", disables Start, Ready and Leave (no repeated
starts), and keeps updating. If case loading fails, the room returns to the
lobby with readiness cleared and the lobby shows a short retry notice — technical
provider names and traces are never shown to players.

## Home screen (authenticated)

- **No unfinished membership:** "Create a room" (language select: English /
  Arabic — this is the room's question language) and "Join by code" (six-character
  code; the input auto-uppercases; the server also trims and lowercases before
  matching, so typos in case or spacing are forgiven).
- **Unfinished membership:** a single **Resume** card is shown instead — the
  design forbids a second membership while one is open (the API would reject it
  with `ALREADY_IN_ROOM`). Lobby/Starting memberships resume to the lobby page;
  an Active game resumes to the game screen (route arrives with the game-screen
  task).
- A Sign out control calls `POST /api/v1/auth/logout` and returns to the public
  home.

## Accessibility, i18n and layout

- All controls are real buttons/links with visible focus rings (`:focus-visible`)
  and the whole flow is keyboard-operable (Enter submits the join form).
- Status and error areas use `role="status"` / `role="alert"` and `aria-live`, so
  screen readers announce gating changes; the ready button reflects its state via
  `aria-pressed`.
- The layout is single-column and works down to 360 px (NFR16); member cards wrap
  gracefully.
- UI chrome is English; user-generated content (names, codes) uses `dir="auto"`.
  The room's Arabic/English choice governs game content, not lobby chrome (NFR15).

## Test hooks (data-testid catalog)

`home`, `home-anonymous`, `resume-card`, `resume-btn`, `create-card`,
`create-language`, `create-submit`, `join-card`, `join-code`, `join-submit`,
`signout-btn`, `home-error`, `lobby`, `room-code`, `room-language`, `hub-state`,
`start-status`, `member-list`, `member` (with `data-user-id`, `data-ready`,
`data-connected`, `data-host`), `member-avatar`, `member-ready`,
`member-connection`, `ready-btn`, `leave-btn`, `start-btn`, `lobby-notice`,
`lobby-error`.

## Known follow-ups (owned by later tasks)

- **Game screen navigation** from the "Preparing the case" state (and for Active
  memberships on Home) — arrives with the game-board task; consume the 202
  `gameId` or the reserved `GameStarted` event.
- **Avatar URL alignment** — point `avatarUrl()` in `lobby.js` at the exact DiceBear
  URL/variant the account pages use, if different from the default.
- **LobbyUpdated does not fire on Start** — the room's status change to `Starting`
  currently publishes no lobby event; non-host clients see the loading state via
  the safety-net poll. If the game-screen task adds a `GameStarted`/`RoomStarting`
  event, the poll's role shrinks to a pure safety net.

## Startup flow (P1-T5)

Start sends `POST /api/v1/rooms/{roomId}/start` with a fresh `Idempotency-Key` UUID. On 202 the
lobby shows "Preparing the case…", disables Start, Ready and Leave, and polls
`GET /api/v1/games/{gameId}/state` until the status is `Active`. It also listens for
`RoomStarting`, `GameStarted` and `StartupFailed` on the room group. `GameStarted` navigates to
`/games/{gameId}`; `StartupFailed` shows a short retry notice and reloads the lobby. Provider
names, traces and fallback internals are never shown.

The game screen at `/games/{gameId}` fetches its role-scoped state and renders the briefing, the
private panel, the public board and an actions area. At 360 px the order is private panel,
public board, actions. The page shell carries no game data; a non-member receives 404 from the
state API.
