# Case payload and authoring guide

Use the [JSON schema](cases/case.schema.json) (draft-07) for each language and player-count
variant. The repository's `.vscode/settings.json` associates the schema with
`data/cases/*/*.json` and `docs/cases/sample-*.json`, so VS Code validates the files without
adding a `$schema` field to the payload. The payload schema keeps `additionalProperties: false`,
which also rejects an accidental `$schema` field.

The [Harbor Log example](cases/sample-harbor-log.json) is a four-player English variant for
reviewing the format. The five reviewed families live in `data/cases/<family>/` and contain
ten files each: `4-en.json`, `4-ar.json`, `5-en.json`, `5-ar.json`, through `8-en.json` and `8-ar.json`.

## Variant rule

Detectives are assigned by the game and never appear in the case file. The suspect count is
therefore the player count minus the detective count:

| Players | Detectives | Suspects | Character keys in the file |
| --- | --- | --- | --- |
| 4 | 1 | 3 | 3 |
| 5 | 1 | 4 | 4 |
| 6 | 2 | 4 | 4 |
| 7 | 2 | 5 | 5 |
| 8 | 2 | 6 | 6 |

A family is authored once with six suspects. Smaller variants remove supporting suspects
while keeping the criminal and the two core innocents, so the same solution stays deducible.
Character keys and clue keys must be identical across every variant of a family; a clue that
needs a removed suspect is omitted from that variant.

## Fields

| Field | Contents | Visibility |
| --- | --- | --- |
| language, playerCount | Variant language and total number of players | Public |
| briefing | Facts known to all players at the start | Public |
| characters | Suspect keys, names and public role descriptions | Public |
| criminalKey | The key of the one criminal in the suspect list | Server only until the game ends |
| scripts | One private script keyed by each suspect's character key | Assigned player only |
| timeline, solution | The complete fictional timeline and answer | Server only until the game ends |
| clues | Clues with a unique key, a release round and an audience | Only the permitted audience after release |

Every character key, script key, criminalKey and character-specific clue must resolve to the
same stable key. Exactly one suspect is the criminal. Every round (1, 2 and 3) needs at least
one clue. A `Character` clue must include `characterKey`; the other audiences must omit it.
Each clue body is limited to 2,000 characters.

## Authoring steps

1. Pick the setting, the criminal and the solution first: who, how, when and why, plus a
   minute-by-minute hidden timeline.
2. Design six suspects: the criminal, two core innocents whose alibis matter, and three
   supporting suspects that can be removed for smaller rooms.
3. Write the public briefing and the private script per suspect. Innocents receive the facts
   they know plus one secret they may withhold; the criminal receives the truth and a cover
   story.
4. Write clues for rounds 1, 2 and 3. Round 1 and round 2 must not reveal the criminal.
   Round 3 must make the solution reasonably deducible.
5. Fill the five player counts in English with identical keys. Derive the smaller variants by
   removing supporting suspects and any clue that requires them.
6. Write the Arabic variants natively, not by machine translation. Keep the same keys,
   rounds, audiences and clue count.
7. Run the validator over every file and fix every issue before review.

## Review checklist

A case is not ready because its JSON parses. A reviewer who did not author the family walks
through every variant and records the result.

- **Facts consistent.** Names, places, times and evidence match across the briefing, every
  script, the timeline and every clue.
- **Timeline holds.** Follow the timeline in order and check each suspect's opportunity and
  alibi. A removed supporting suspect must not be required by the remaining clue chain.
- **Clues allow a reasonable solution.** Play the clues round by round and verify that the
  detectives can identify the criminal by round 3 without guessing.
- **No clue leaks the criminal early.** Round 1 and round 2 clues, and every public character
  description, must not identify the criminal by themselves.
- **English and Arabic equal in meaning.** Compare each variant pair for the same facts, clue
  count, rounds, audiences and character references. No extra or missing clue.
- **Role counts hold.** The suspect count matches the player count table and there is exactly
  one criminal.

## Sign-off record

The author is recorded per family. A different person must review and sign before the family
is used by bootstrap. Human sign-off is still pending for the generated families; the
automated validator and the cross-language clue-shape checks pass for all 50 files.

| Family | Author | Reviewer | Date | Result |
| --- | --- | --- | --- | --- |
| harbor-log | Mennatullah Mahmoud Fathy Abdullah | Pending | Pending | Pending human review |
| silent-observatory | Mennatullah Mahmoud Fathy Abdullah | Pending | Pending | Pending human review |
| last-ferry | Mennatullah Mahmoud Fathy Abdullah | Pending | Pending | Pending human review |
| gallery-mask | Mennatullah Mahmoud Fathy Abdullah | Pending | Pending | Pending human review |
| midnight-train | Mennatullah Mahmoud Fathy Abdullah | Pending | Pending | Pending human review |

## Validation codes

`CaseValidator.Validate(payloadJson, expectedLanguage, expectedPlayerCount)` returns a
`ValidationReport` with `IsValid` and a list of issues. Each issue carries a stable `code`, a
JSON `path` and a public `message`.

| Code | Meaning |
| --- | --- |
| CASE_REQUIRED, CASE_UNKNOWN_FIELD, CASE_DUPLICATE_FIELD | Required, unknown or duplicated JSON fields |
| CASE_JSON_INVALID, CASE_SHAPE_INVALID, CASE_TOO_LARGE | Malformed JSON, wrong shape or oversized payload |
| CASE_LANGUAGE_UNSUPPORTED, CASE_LANGUAGE_MISMATCH | Language is not en/ar or does not match the room |
| CASE_PLAYER_COUNT_RANGE, CASE_PLAYER_COUNT_MISMATCH | Player count is outside 4-8 or does not match the room |
| CASE_CHARACTER_COUNT, CASE_CHARACTER_KEY_INVALID, CASE_CHARACTER_KEY_DUPLICATE | Wrong suspect count or invalid/duplicate character keys |
| CASE_CHARACTER_NAME_EMPTY, CASE_CHARACTER_ROLE_EMPTY | Empty character text |
| CASE_CRIMINAL_KEY_INVALID, CASE_CRIMINAL_UNKNOWN | Invalid criminal key or criminal not in the suspect list |
| CASE_SCRIPTS_EMPTY, CASE_SCRIPTS_COUNT, CASE_SCRIPT_KEY_UNKNOWN, CASE_SCRIPT_MISSING, CASE_SCRIPT_EMPTY | Missing, extra or empty private scripts |
| CASE_TIMELINE_EMPTY, CASE_TIMELINE_TIME_INVALID, CASE_TIMELINE_ORDER, CASE_TIMELINE_EVENT_EMPTY | Missing or invalid timeline |
| CASE_SOLUTION_EMPTY | Missing solution |
| CASE_CLUES_EMPTY, CASE_CLUES_TOO_MANY | Missing or too many clues |
| CASE_CLUE_KEY_INVALID, CASE_CLUE_KEY_DUPLICATE | Invalid or duplicate clue keys |
| CASE_CLUE_ROUND_INVALID, CASE_CLUE_ROUND_MISSING | Round outside 1-3 or a round with no clue |
| CASE_CLUE_AUDIENCE_INVALID, CASE_CLUE_CHARACTER_REQUIRED, CASE_CLUE_CHARACTER_NOT_ALLOWED, CASE_CLUE_CHARACTER_UNKNOWN | Invalid audience or character reference |
| CASE_CLUE_BODY_EMPTY, CASE_CLUE_BODY_TOO_LONG | Empty or oversized clue body |

The schema checks shape. The validator checks the rules the schema cannot express: unique
character and clue keys, the criminal is a known suspect, scripts and clue references
resolve, and the payload is not oversized. Structural validation cannot prove that a mystery
is solvable; that remains the human review above.
