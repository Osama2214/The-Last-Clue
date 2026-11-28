"""Build the POST /api/v1/admin/cases/bootstrap request body from data/cases.

Usage:
    python3 tools/build-bootstrap-request.py [--stdout]

The payload of each variant is embedded as a JSON string, because the bootstrap endpoint
validates the raw payload with CaseValidator before storing it.
"""
from __future__ import annotations

import argparse
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
CASES = ROOT / "data" / "cases"
OUTPUT = ROOT / "data" / "bootstrap-request.json"

TITLES = {
    "harbor-log": "The Vanished Harbor Log",
    "silent-observatory": "The Silent Observatory",
    "last-ferry": "The Last Ferry",
    "gallery-mask": "The Gallery Mask",
    "midnight-train": "The Midnight Train",
}


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--stdout", action="store_true", help="write the request to stdout")
    args = parser.parse_args()

    families = []
    for folder in sorted(path for path in CASES.iterdir() if path.is_dir()):
        family = folder.name
        if family not in TITLES:
            raise SystemExit(f"Unknown family folder: {family}")

        variants = []
        for path in sorted(folder.glob("*.json")):
            payload = json.loads(path.read_text(encoding="utf-8"))
            variants.append({
                "playerCount": payload["playerCount"],
                "language": payload["language"],
                "payloadJson": json.dumps(payload, ensure_ascii=False, separators=(",", ":")),
            })

        if len(variants) != 10:
            raise SystemExit(f"{family} has {len(variants)} variants; expected 10")
        families.append({"caseKey": family, "title": TITLES[family], "variants": variants})

    if len(families) != 5:
        raise SystemExit(f"Found {len(families)} families; expected 5")

    request = {"families": families}
    text = json.dumps(request, ensure_ascii=False, indent=2) + "\n"
    if args.stdout:
        print(text, end="")
    else:
        OUTPUT.write_text(text, encoding="utf-8")
        print(f"wrote {OUTPUT} ({len(families)} families, {sum(len(f['variants']) for f in families)} variants)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
