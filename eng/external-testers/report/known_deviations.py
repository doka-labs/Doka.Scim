"""Compare the results of a run with the expected non-passing results in known-deviations.json.

Why Python: report.py uses it; reading JSON needs only the standard library.
"""

import json
from collections import defaultdict
from collections.abc import Iterable
from dataclasses import dataclass
from pathlib import Path
from typing import TypedDict

from tester_results import RunError

type Key = tuple[str, str, str]


class Quote(TypedDict):
    """The RFC text an entry relies on."""

    document: str
    section: str
    lines: str
    quote: str
    url: str


class Source(TypedDict):
    """Another source of an entry."""

    title: str
    url: str
    retrieved: str


class Entry(TypedDict):
    """An expected non-passing result."""

    tester: str
    check: str
    profiles: list[str]
    result: str
    category: str
    reason: str
    rfc: list[Quote]
    sources: list[Source]
    adr: str | None
    issue: str | None


class Unlisted(TypedDict):
    """A non-passing result without a matching entry; listed is the result the file expects instead, if any."""

    tool: str
    check: str
    result: str
    listed: str | None


class Stale(TypedDict):
    """An entry whose check passed, returned another result or did not run."""

    tool: str
    check: str
    listed: str
    observed: str


@dataclass(frozen=True)
class Row:
    """The result of one check, reduced to what the comparison needs."""

    tool: str
    ident: str
    result: str


@dataclass(frozen=True)
class Deviations:
    """The results of one profile, split against the known deviations."""

    expected: list[Entry]
    unlisted: list[Unlisted]
    stale: list[Stale]


def read_known_deviations(path: Path) -> dict[Key, Entry]:
    """Return the entries of the known deviations file, keyed by tester, check ID and profile."""
    if not path.is_file():
        raise RunError(f"{path.name} is missing; it lists the expected non-passing results")

    listed: list[Entry] = json.loads(path.read_text(encoding="utf-8"))["entries"]
    entries: dict[Key, Entry] = {}
    for entry in listed:
        for profile in entry["profiles"]:
            key = (entry["tester"], entry["check"], profile)
            if key in entries:
                raise RunError(f"{path.name} lists {key} twice")

            entries[key] = entry

    return entries


def match_deviations(rows: Iterable[Row], entries: dict[Key, Entry], profile: str) -> Deviations:
    """Split every result of the run, passing ones included, against the entries of its profile."""
    expected: list[Entry] = []
    unlisted: list[Unlisted] = []
    seen: defaultdict[tuple[str, str], set[str]] = defaultdict(set)
    for row in rows:
        seen[row.tool, row.ident].add(row.result)
        if row.result == "PASS":
            continue

        entry = entries.get((row.tool, row.ident, profile))
        if entry and entry["result"] == row.result:
            expected.append(entry)
        else:
            listed = entry["result"] if entry else None
            unlisted.append({"tool": row.tool, "check": row.ident, "result": row.result, "listed": listed})

    stale: list[Stale] = []
    for (tool, ident, owner), entry in entries.items():
        results = seen.get((tool, ident), set())
        if owner == profile and entry["result"] not in results:
            observed = ", ".join(sorted(results)) or "not run"
            stale.append({"tool": tool, "check": ident, "listed": entry["result"], "observed": observed})

    return Deviations(expected, unlisted, stale)
