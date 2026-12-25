"""Read and write passing-checks.json, the checks of each tester that pass in each profile.

Usage: python3 eng/external-testers/report/passing_checks.py <results directory of a run>

The script writes the file again from the summary.json of every profile of the run. report.py fails a run in which
a listed check left no result.

Why Python: the report scripts use it; reading and writing JSON needs only the standard library.
"""

import json
import sys
from collections import defaultdict
from pathlib import Path
from typing import TypedDict

from known_deviations import Check
from reason_page import PROFILES
from tester_results import RunError

FILE = Path(__file__).with_name("passing-checks.json")


class PassingGroup(TypedDict):
    """The checks of one tester that pass in exactly these profiles."""

    tester: str
    profiles: list[str]
    checks: list[str]


def read_passing_checks(profile: str) -> frozenset[Check]:
    """Return tester and check ID of every check that passes in the profile."""
    if not FILE.is_file():
        raise RunError(f"{FILE.name} is missing; it lists the checks that pass")

    groups: list[PassingGroup] = json.loads(FILE.read_text(encoding="utf-8"))

    return frozenset(
        (group["tester"], check) for group in groups if profile in group["profiles"] for check in group["checks"]
    )


def group_checks(run: Path) -> list[PassingGroup]:
    """Group the passing checks of a run by tester and by the profiles they pass in."""
    owners: defaultdict[Check, list[str]] = defaultdict(list)
    for profile in PROFILES:
        passing: dict[str, list[str]] = json.loads((run / profile / "summary.json").read_bytes())["passing"]
        for tester, checks in passing.items():
            for check in checks:
                owners[tester, check].append(profile)

    groups: defaultdict[tuple[str, tuple[str, ...]], list[str]] = defaultdict(list)
    for (tester, check), profiles in owners.items():
        groups[tester, tuple(profiles)].append(check)

    return [
        {"tester": tester, "profiles": list(profiles), "checks": sorted(checks)}
        for (tester, profiles), checks in sorted(groups.items())
    ]


def main() -> None:
    """Write the file from the results directory on the command line."""
    if len(sys.argv) != 2:
        sys.exit(__doc__)

    FILE.write_text(json.dumps(group_checks(Path(sys.argv[1])), indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
