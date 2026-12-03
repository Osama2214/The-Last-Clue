# Demo script

Live site: https://lastclue-whv1f.azurewebsites.net. You need 4 players on 4 devices or browser profiles, plus one admin account. Allow about 30 minutes.

## Before the demo

- `/health/ready` returns 200.
- The 4 player accounts and the admin account can sign in.
- Azure Portal is open on the App Service `lastclue-whv1f` (for the outage and restart steps).

## 1. Sign-in and room (3 min)

1. Player 1 signs in and opens **Create Room** (English).
2. Players 2–4 sign in and join with the room code.
3. Show the lobby: the members and their ready and connection state update live on every screen.
4. Everyone presses **Ready**. The host starts the game.

## 2. A full game (10 min)

1. The startup screen shows "generating". An AI case is usually ready in 5 to 15 s.
2. Show that each player sees only their own role and private clues: detective, suspects, criminal.
3. Play one round: statements, a detective question and an answer, the clue release, and the vote.
4. Play until a result. Show the result screen with the roles revealed and the points.
5. Open the profile and the leaderboard to show the new points.

## 3. Reconnect (2 min)

1. Start a second game. During a phase, one player closes their tab or switches off the network.
2. The others see "Reconnecting" and the game pauses.
3. The player comes back within 60 s. The game resumes with the timer extended by the pause.

## 4. Restart recovery (5 min)

1. While the second game is active, restart the App Service in Azure Portal (**Restart**).
2. Azure starts a new instance first, and the old one keeps serving the game meanwhile. The switch takes about 3 to 4 minutes, so keep playing.
3. At the switch, players see "Reconnecting" for a few seconds, reconnect to the new instance, and the game continues.
4. If a player does not reconnect within the 60 s grace, the game is cancelled with no points. That is the designed behaviour, so say so if it happens.

## 5. AI outage (6 min)

1. In Azure Portal, under **Environment variables**, add `AiProvider__KnownOutage` = `true` and apply it. The site restarts.
2. Wait about 4 minutes for the restart to switch over (the old instance still answers until then), then start a new game.
3. The game starts from a saved case in about 2 to 6 s, with no AI call.
4. Remove the setting afterwards. The site restarts again, and `/health/ready` can return 503 for about 20 s after the switch.

## 6. Admin (3 min)

1. Sign in as the admin and open `/admin`.
2. **Cases:** the case library, with families, versions and validated variants.
3. **Games:** the games just played and their status.
4. **Users**, **Settings** and **Audit:** the audit log shows the admin actions.

## After the demo

- Confirm that `AiProvider__KnownOutage` is removed.
