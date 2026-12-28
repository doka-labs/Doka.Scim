"""Compare the results of a run with known-deviations.json and passing-checks.json.

Why Python: the report scripts use it; reading JSON needs only the standard library.
"""

import json
from collections import defaultdict
from collections.abc import Collection, Iterable
from dataclasses import dataclass
from pathlib import Path
from typing import TypedDict

from tester_results import RunError

type Key = tuple[str, str, str]
type Check = tuple[str, str]

# WHY: The order of the pages: what is wrong on the side of a tester comes before what Doka.Scim chose.
CATEGORY_TITLES = {
    "tester-defect": "Defects of a tester",
    "invalid-test-data": "Invalid test data",
    "tester-assumption": "Expectations the RFC does not state",
    "tester-limit": "Limits of a tester",
    "may-not-used": "Optional features not in use",
    "adr-decision": "Decisions of Doka.Scim",
    "environment-tradeoff": "Deliberate settings of the test environment",
}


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
    """An expected non-passing result with its reason."""

    tester: str
    check: str
    profiles: list[str]
    result: str
    cause: str
    title: str
    category: str
    reason: str
    measurement: str
    rfc: list[Quote]
    sources: list[Source]
    adr: str | None
    issue: str | None


class ReasonRecord(TypedDict):
    """A reason in the file, shared by every entry that names it."""

    title: str
    category: str
    reason: str
    measurement: str
    rfc: list[Quote]
    sources: list[Source]
    adr: str | None
    issue: str | None


class EntryRecord(TypedDict):
    """An entry in the file; reason is the ID of a reason record."""

    tester: str
    check: str
    profiles: list[str]
    result: str
    reason: str


class DeviationFile(TypedDict):
    """The content of known-deviations.json that the reports use."""

    categories: dict[str, str]
    reasons: dict[str, ReasonRecord]
    entries: list[EntryRecord]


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
    vanished: list[Check]
    unrecorded: list[Check]


def read_deviation_file(path: Path) -> DeviationFile:
    """Return the known deviations file; every reason must have a known category and at least one entry."""
    if not path.is_file():
        raise RunError(f"{path.name} is missing; it lists the expected non-passing results")

    document: DeviationFile = json.loads(path.read_text(encoding="utf-8"))
    used = {entry["reason"] for entry in document["entries"]}
    if used != set(document["reasons"]):
        names = ", ".join(sorted(used ^ set(document["reasons"])))
        raise RunError(f"{path.name} has reasons without an entry or entries without a reason: {names}")

    unknown = {reason["category"] for reason in document["reasons"].values()} - set(document["categories"])
    if unknown:
        raise RunError(f"{path.name} uses unknown categories: {', '.join(sorted(unknown))}")

    return document


def known_entries(document: DeviationFile) -> dict[Key, Entry]:
    """Return the entries with their reasons, keyed by tester, check ID and profile."""
    entries: dict[Key, Entry] = {}
    for record in document["entries"]:
        reason = document["reasons"][record["reason"]]
        entry: Entry = {
            "tester": record["tester"],
            "check": record["check"],
            "profiles": record["profiles"],
            "result": record["result"],
            "cause": record["reason"],
            "title": reason["title"],
            "category": reason["category"],
            "reason": reason["reason"],
            "measurement": reason["measurement"],
            "rfc": reason["rfc"],
            "sources": reason["sources"],
            "adr": reason["adr"],
            "issue": reason["issue"],
        }

        for profile in entry["profiles"]:
            key = (entry["tester"], entry["check"], profile)
            if key in entries:
                raise RunError(f"known-deviations.json lists {key} twice")

            entries[key] = entry

    return entries


def match_deviations(
    rows: Iterable[Row], entries: dict[Key, Entry], passing: Collection[Check], profile: str
) -> Deviations:
    """Split every result of the run, passing ones included, against the entries and passing checks of its profile."""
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

    # WHY: A tester that no longer runs a check reports nothing for it. Only the stored list shows that a check that
    # passed is gone.
    vanished = sorted(set(passing) - seen.keys())
    unrecorded = sorted({check for check, results in seen.items() if "PASS" in results} - set(passing))

    return Deviations(expected, unlisted, stale, vanished, unrecorded)
