# Writing a game action

Add `[Authorize]` and `[IdempotencyFilter]` to the action. Build a `GameCommandRequest` using the authenticated user ID, the GUID from `IdempotencyFilter.GetRequestId`, a stable operation name, the game ID, the expected version and the validated request DTO. The fingerprint sorts object keys and includes the operation, target and expected version. Use a fresh key after changing the request.

Use `ExecuteGameActionAsync` for player actions. It runs the action guard inside the same serialized transaction and skips the strict version check: a stale client version is accepted only when the requested round and phase still match and every current check passes. `ExecuteGameAsync` keeps the strict version check for timer and other system commands. `authorize` must check current visibility on both new and replayed requests; the guard is skipped on replay.

```csharp
var response = await runner.ExecuteGameActionAsync(command,
    (game, _) => AuthorizeMemberAsync(game, userId),
    (game, now, token) => guard.RequireSuspectAsync(
        game, userId, input.Round, phase, input.ExpectedStateVersion, now, token),
    async (game, now, nextVersion, token) =>
    {
        var statement = await statements.StageAsync(game, input, now, token);
        return new GameCommandChange(
            new GameCommandResponse(201, JsonSerializer.SerializeToElement(new { statement.Id, nextVersion })),
            [events.StatementRecorded(statement)]);
    }, cancellationToken);
return new JsonResult(response.Body) { StatusCode = response.StatusCode };
```

The example service names stand for action-specific code. Stage writes through the same scoped context. The runner increments the version and saves the state, outbox and receipt together. Keep provider calls and other external side effects outside the handler. A write conflict rolls back, reloads and rechecks access and version before retrying, with at most two retries.

For start, use `ExecuteStartAsync` with the room ID in the payload. Its access check gets the saved game ID on replay. The new-start handler must lock the room, recheck its start rules and stage the game and generation job. The runner commits the start writes with the receipt.

## Action guard checklist

A new action should call the guard with the required role, the requested round and phase, the expected version and the runner's server time:

- `RequireDetectiveAsync` for detective-only actions.
- `RequireSuspectAsync` for innocent or criminal actions.
- The guard checks account, membership, role, active status, shared pause, round, phase, deadline and future version.
- After the guard, recheck action-specific quotas (one statement, two questions, one answer) inside the same transaction.
- Return 409 `PHASE_CHANGED` for a stale phase, pause or deadline; 403 for a role or active-status failure; 404 for a non-member.

A replayed idempotency key returns the saved authorized response and does not run the guard or apply the action again.
