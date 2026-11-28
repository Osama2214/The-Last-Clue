"""Validate the 50 generated fallback variants before the C# validator sees them."""
from __future__ import annotations

import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CASES = ROOT / "data" / "cases"
SUSPECTS = {4: 3, 5: 4, 6: 4, 7: 5, 8: 6}
KEY = re.compile(r"^[a-z][a-z0-9_-]*$")


def fail(path: Path, message: str) -> None:
    raise AssertionError(f"{path}: {message}")


def validate(path: Path, data: dict) -> None:
    language = data.get("language")
    player_count = data.get("playerCount")
    if language not in ("en", "ar"):
        fail(path, "language")
    if player_count not in SUSPECTS:
        fail(path, "playerCount")
    if not data.get("briefing", "").strip():
        fail(path, "briefing")
    characters = data.get("characters") or []
    if len(characters) != SUSPECTS[player_count]:
        fail(path, f"expected {SUSPECTS[player_count]} characters, got {len(characters)}")
    keys = [character.get("key") for character in characters]
    if len(set(keys)) != len(keys):
        fail(path, "duplicate character key")
    for character in characters:
        if not KEY.match(character.get("key", "")):
            fail(path, f"bad character key {character.get('key')}")
        if not character.get("name", "").strip() or not character.get("roleDescription", "").strip():
            fail(path, "empty character text")
    criminal = data.get("criminalKey")
    if criminal not in keys:
        fail(path, "criminal not in characters")
    scripts = data.get("scripts") or {}
    if set(scripts) != set(keys):
        fail(path, "scripts do not match characters")
    if any(not value.strip() for value in scripts.values()):
        fail(path, "empty script")
    timeline = data.get("timeline") or []
    if not timeline:
        fail(path, "empty timeline")
    times = []
    for entry in timeline:
        if not re.match(r"^(?:[01][0-9]|2[0-3]):[0-5][0-9]$", entry.get("time", "")):
            fail(path, f"bad time {entry.get('time')}")
        times.append(entry["time"])
        if not entry.get("event", "").strip():
            fail(path, "empty timeline event")
    if times != sorted(times):
        fail(path, "timeline not ordered")
    if not data.get("solution", "").strip():
        fail(path, "empty solution")
    clues = data.get("clues") or []
    if not clues:
        fail(path, "empty clues")
    clue_keys = [clue.get("key") for clue in clues]
    if len(set(clue_keys)) != len(clue_keys):
        fail(path, "duplicate clue key")
    rounds = set()
    for clue in clues:
        if clue.get("round") not in (1, 2, 3):
            fail(path, f"bad round {clue.get('round')}")
        rounds.add(clue["round"])
        audience = clue.get("audience")
        if audience not in ("Public", "Detectives", "Character"):
            fail(path, f"bad audience {audience}")
        character = clue.get("characterKey")
        if audience == "Character":
            if character not in keys:
                fail(path, f"bad character clue {clue.get('key')}")
        elif character is not None:
            fail(path, f"characterKey on {audience} clue {clue.get('key')}")
        if not clue.get("body", "").strip():
            fail(path, "empty clue body")
        if len(clue.get("body", "")) > 2000:
            fail(path, "clue body too long")
    if rounds != {1, 2, 3}:
        fail(path, f"missing rounds {sorted(rounds)}")


def main() -> int:
    paths = sorted(CASES.glob("*/*.json"))
    if len(paths) != 50:
        raise AssertionError(f"expected 50 variants, found {len(paths)}")

    families: dict[str, dict[tuple[int, str], dict]] = {}
    for path in paths:
        data = json.loads(path.read_text(encoding="utf-8"))
        validate(path, data)
        families.setdefault(path.parent.name, {})[(data["playerCount"], data["language"])] = data

    for family, variants in families.items():
        if len(variants) != 10:
            raise AssertionError(f"{family} has {len(variants)} variants")
        for player_count in (4, 5, 6, 7, 8):
            en = variants[(player_count, "en")]
            ar = variants[(player_count, "ar")]
            if en["criminalKey"] != ar["criminalKey"]:
                raise AssertionError(f"{family} {player_count}: criminal mismatch")
            if [c["key"] for c in en["characters"]] != [c["key"] for c in ar["characters"]]:
                raise AssertionError(f"{family} {player_count}: character keys differ")
            if [c["key"] for c in en["clues"]] != [c["key"] for c in ar["clues"]]:
                raise AssertionError(f"{family} {player_count}: clue keys differ")
            if [(c["round"], c["audience"], c.get("characterKey")) for c in en["clues"]] != [
                (c["round"], c["audience"], c.get("characterKey")) for c in ar["clues"]
            ]:
                raise AssertionError(f"{family} {player_count}: clue shapes differ")
            if len(en["timeline"]) != len(ar["timeline"]):
                raise AssertionError(f"{family} {player_count}: timeline length differs")
            if len(en["solution"]) == 0 or len(ar["solution"]) == 0:
                raise AssertionError(f"{family} {player_count}: empty solution")

    print("All 50 variants passed structural and cross-language checks.")
    for family in sorted(families):
        print(f"  {family}: {len(families[family])} variants")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
