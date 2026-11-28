"""Build the one-page solution + clue map handed to a reviewer."""
from __future__ import annotations

import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CASES = ROOT / "data" / "cases"
OUT = ROOT / "docs" / "cases" / "clue-map.md"

FAMILIES = [
    ("harbor-log", "The Vanished Harbor Log"),
    ("silent-observatory", "The Silent Observatory"),
    ("last-ferry", "The Last Ferry"),
    ("gallery-mask", "The Gallery Mask"),
    ("midnight-train", "The Midnight Train"),
]


def load(family: str, player_count: int, language: str = "en") -> dict:
    return json.loads((CASES / family / f"{player_count}-{language}.json").read_text(encoding="utf-8"))


def main() -> int:
    lines = [
        "# Solution and clue map",
        "",
        "One page per family for the reviewer. Read the solution first, then walk the clue",
        "chain round by round. The four-player variant is the smallest chain; the eight-player",
        "variant adds supporting suspects and their clues. Character and clue keys are identical",
        "in every variant.",
        "",
    ]

    for family, title in FAMILIES:
        small = load(family, 4)
        full = load(family, 8)
        lines += [f"## {title}", "", f"**Family key:** `{family}`", ""]
        lines += [f"**Solution (English):** {small['solution']}", ""]
        lines += [f"**Solution (Arabic):** {load(family, 4, 'ar')['solution']}", ""]

        lines += ["### Four-player clue chain", "", "| Round | Clue key | Audience | Recipient |", "| --- | --- | --- | --- |"]
        for clue in small["clues"]:
            lines.append(
                f"| {clue['round']} | `{clue['key']}` | {clue['audience']} | "
                f"{clue.get('characterKey') or '-'} |")

        lines += ["", "### Eight-player additions", "", "| Round | Clue key | Audience | Recipient |", "| --- | --- | --- | --- |"]
        small_keys = {clue["key"] for clue in small["clues"]}
        for clue in full["clues"]:
            if clue["key"] in small_keys:
                continue
            lines.append(
                f"| {clue['round']} | `{clue['key']}` | {clue['audience']} | "
                f"{clue.get('characterKey') or '-'} |")
        lines += [""]

    OUT.write_text("\n".join(lines) + "\n", encoding="utf-8")
    print(f"wrote {OUT}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
