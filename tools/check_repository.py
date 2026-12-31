#!/usr/bin/env python3
"""Refuses what must never enter this repository: game files, captures, secrets and quoted game text.

Usage:
    python3 tools/check_repository.py            # every file git knows or would add
    python3 tools/check_repository.py --staged   # what the next commit holds (the pre-commit hook)
"""
import json
import re
import subprocess
import sys

MEGABYTE = 1024 * 1024
MAXIMUM_SIZE = MEGABYTE
# Written by hand, one record a line, and legitimately large.
LARGE = {"content/npcs/dialogues.json": 8 * MEGABYTE, "content/quests/objectives.json": 4 * MEGABYTE,
         "content/npcs/spawns.json": 4 * MEGABYTE}

# The server's own state and what the importer builds.
PRIVATE_FOLDERS = ("client/", "imported/", "data/", "logs/")
GAME_FILES = re.compile(r"\.(bundle|assets|resS|resource|swf|d2[oipa]|dlm|ele|pcap|pcapng|cap|db|sqlite|dll|exe|so|zip|7z|rar|gz)$", re.I)
SECRET_FILES = re.compile(r"(^|/)(\.env|id_rsa|id_ed25519)$|\.(pem|key|pfx|p12)$", re.I)

# The first bytes of a Unity bundle, network captures, SQLite, Windows and Linux programs.
SIGNATURES = {b"UnityFS": "Unity bundle", b"UnityRaw": "Unity bundle", b"\xd4\xc3\xb2\xa1": "network capture",
              b"\xa1\xb2\xc3\xd4": "network capture", b"\n\r\r\n": "network capture", b"SQLite format 3": "database",
              b"MZ": "Windows program", b"\x7fELF": "Linux program"}

SECRETS = re.compile(
    r"-----BEGIN [A-Z ]*PRIVATE KEY-----|\bgh[pousr]_[A-Za-z0-9]{36}|\bgithub_pat_[A-Za-z0-9_]{40,}|\bAKIA[0-9A-Z]{16}\b")
# A folder of somebody's computer says who they are.
HOME_FOLDER = re.compile(r"[A-Za-z]:\\+Users\\+(?!<|%|\$)[\w.-]+|/home/(?!<|\$|vulbis\b)[a-z][\w.-]+/")

# Free text in content/ ends up quoting the game: the rules go by numeric id.
CONTENT_TEXT = {"why", "what", "_comment", "_source", "_", "evidence", "note", "notes", "source"}
LONGEST_TEXT = 60


def git(*arguments):
    return subprocess.run(["git", *arguments], check=True, capture_output=True).stdout


def files(staged):
    listed = git("diff", "--cached", "--name-only", "--diff-filter=ACMR", "-z") if staged else \
        git("ls-files", "--cached", "--others", "--exclude-standard", "-z")
    return sorted({name for name in listed.decode().split("\0") if name})


def read(name, staged):
    if staged:
        return git("show", ":" + name)
    try:
        with open(name, "rb") as file:
            return file.read()
    except FileNotFoundError:  # deleted and not committed yet
        return None


def content_problems(value, key=""):
    if isinstance(value, dict):
        for name, inner in value.items():
            if name in CONTENT_TEXT and isinstance(inner, (str, list)):
                yield f"has a '{name}' field: explain it in the commit, not in the data"
            yield from content_problems(inner, name)
    elif isinstance(value, list):
        for inner in value:
            yield from content_problems(inner, key)
    elif isinstance(value, str) and len(value) > LONGEST_TEXT and re.search(r"[^\W\d_]{2,} [^\W\d_]{2,}", value):
        yield f"'{key}' looks like quoted text: {value[:40]}..."


def problems(name, data):
    if name.startswith(PRIVATE_FOLDERS):
        yield "is in a folder that never enters the repository"
    if GAME_FILES.search(name):
        yield "has the extension of a game file, a capture, a database or a program"
    if SECRET_FILES.search(name):
        yield "is a key or a settings file with secrets"
    if len(data) > LARGE.get(name, MAXIMUM_SIZE):
        yield f"is too large ({len(data) // 1024} KB)"
    for start, what in SIGNATURES.items():
        if data.startswith(start):
            yield f"is a {what}"
    if b"\0" in data[:8192]:
        return
    try:
        text = data.decode("utf-8")
    except UnicodeDecodeError:
        yield "is not UTF-8"
        return
    if SECRETS.search(text):
        yield "holds a key or a token"
    if found := HOME_FOLDER.search(text):
        yield f"names a folder of somebody's computer: {found.group()}"
    if name.startswith("content/") and name.endswith(".json"):
        try:
            yield from sorted(set(content_problems(json.loads(text))))
        except ValueError as error:
            yield f"is not valid JSON: {error}"


def undocumented(manifest, guide):
    """The settings of a module its guide does not list with their default."""
    for field in json.loads(manifest)["settings"]["fields"]:
        if "default" in field and field["key"] != "Enabled" and f"| `{field['key']}` | {json.dumps(field['default'])} |" not in guide:
            yield f"does not list the setting {field['key']} with its default"


def main():
    staged = "--staged" in sys.argv[1:]
    found = 0
    names = files(staged)
    for name in names:
        data = read(name, staged)
        if data is None:
            continue
        for problem in problems(name, data):
            print(f"{name}: {problem}")
            found += 1
    if manifest := read("mods/Playerbots/manifest.json", staged):
        for guide in ("docs/en/bots.md", "docs/pt-BR/bots.md"):
            for problem in undocumented(manifest, (read(guide, staged) or b"").decode("utf-8")):
                print(f"{guide}: {problem}")
                found += 1
    print(f"{len(names)} file(s) checked, {found} problem(s).")
    return 1 if found else 0


if __name__ == "__main__":
    sys.exit(main())
