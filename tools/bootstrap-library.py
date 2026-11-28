"""Sign in as an administrator and post data/bootstrap-request.json to the running app.

Usage:
    python3 tools/build-bootstrap-request.py
    python3 tools/bootstrap-library.py --email admin@example.test [--base-url http://localhost:5102]

The password is read from the LAST_CLUE_ADMIN_PASSWORD environment variable, or prompted
for without echo. It is never printed. The script exits with a non-zero code on failure.
A 409 response means the library is already bootstrapped.
"""
from __future__ import annotations

import argparse
import getpass
import html
import http.cookiejar
import json
import os
import re
import sys
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
REQUEST = ROOT / "data" / "bootstrap-request.json"
TOKEN = re.compile(r'<meta\s+name="csrf-token"\s+content="([^"]*)"', re.IGNORECASE)
LOCAL_HOSTS = {"localhost", "127.0.0.1", "[::1]"}


class LocalCookiePolicy(http.cookiejar.DefaultCookiePolicy):
    """Sends Secure cookies to a local development host over plain HTTP, as browsers do."""

    def return_ok_secure(self, cookie, request):
        host = urllib.parse.urlsplit(request.get_full_url()).hostname or ""
        return host in LOCAL_HOSTS or super().return_ok_secure(cookie, request)


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--email", required=True, help="administrator email")
    parser.add_argument("--base-url", default="http://localhost:5102", help="application address")
    args = parser.parse_args()

    if not REQUEST.exists():
        print(f"{REQUEST} is missing. Run tools/build-bootstrap-request.py first.", file=sys.stderr)
        return 1

    password = os.environ.get("LAST_CLUE_ADMIN_PASSWORD") or getpass.getpass("Administrator password: ")
    base = args.base_url.rstrip("/")
    opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(http.cookiejar.CookieJar(policy=LocalCookiePolicy())))

    def token() -> str:
        with opener.open(base + "/") as response:
            match = TOKEN.search(response.read().decode("utf-8"))
        if not match:
            raise RuntimeError("The home page has no csrf-token meta tag.")
        return html.unescape(match.group(1))

    def post(path: str, body: bytes) -> tuple[int, str]:
        request = urllib.request.Request(
            base + path, data=body, method="POST",
            headers={"Content-Type": "application/json", "X-CSRF-TOKEN": token()})
        try:
            with opener.open(request) as response:
                return response.status, response.read().decode("utf-8")
        except urllib.error.HTTPError as error:
            return error.code, error.read().decode("utf-8")

    try:
        status, _ = post("/api/v1/auth/login", json.dumps({"email": args.email, "password": password}).encode())
        if status != 200:
            print(f"Sign-in failed with HTTP {status}. Check the email, password and seeded roles.", file=sys.stderr)
            return 1

        status, body = post("/api/v1/admin/cases/bootstrap", REQUEST.read_bytes())
    except (urllib.error.URLError, RuntimeError) as error:
        print(f"Could not reach {base}: {error}", file=sys.stderr)
        return 1

    if status == 201:
        print(f"Case library bootstrapped: {body}")
        return 0
    if status == 409:
        print("The case library is already bootstrapped.")
        return 0
    print(f"Bootstrap failed with HTTP {status}: {body[:500]}", file=sys.stderr)
    return 1


if __name__ == "__main__":
    sys.exit(main())
