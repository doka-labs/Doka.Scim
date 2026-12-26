"""Turn the raw results of one conformance run into the three public HTML reports and a text summary.

Usage: python report.py <results directory of one profile>

Inputs are the directories that run-tester.sh writes, one per tester, the results of check_profile.py and the
gate settings of the run. Outputs under html/ are scim-compliance.html, the interactive report that
scim2/test-suite generates from its own results, and scim-conformance-checks.html, a self-contained table of
the profile checks and of every scim-validator, scim2-tester and Okta spec test check with its result and RFC
reference. scim-expected-deviations.html explains every known deviation of every profile. summary.json lists the
counts, every non-passing check and every skipped or untested check with its reason; summary.txt, which the job
prints, holds the counts and names only the deviations that known-deviations.json does not list.

known-deviations.json next to this script lists the non-passing results that are expected, each with its reason,
RFC lines and sources. The two reports of the checks show those rows separately as expected; the summary flags every
non-passing row that the file does not list and every listed row whose check passed or did not run.

The run fails (exit 1) when a tester left no status, a status belongs to another run, an expected result file is
missing, a tester produced no result, a profile check failed or is missing, a non-passing row is not listed in
known-deviations.json, a check of passing-checks.json left no result, or a report would publish a token or key. The
reports and the summary are written before that, so they name the rows. A listed row does not fail the run, and neither
does a listed row whose check passed or did not run. A tester without results is shown as aborted, never as an empty
passing table.

Why Python: the results come from Java, Python and Go tools; reading XML, JSON and source catalogs needs only the
standard library, and the script runs in the same pinned image as the other helpers.
"""

import argparse
import dataclasses
import datetime
import json
import os
import re
import sys
from collections import Counter
from collections.abc import Iterable, Sequence
from dataclasses import dataclass
from pathlib import Path
from typing import NotRequired, TypedDict

from known_deviations import DeviationFile, Row, known_entries, match_deviations, read_deviation_file
from passing_checks import read_passing_checks
from reason_page import render_reason_report
from report_page import TOOLS, CheckReport, RunInfo, ToolRun, annotate_suite_report, render_check_report
from tester_results import (
    Check,
    ProfileCheckResult,
    RunError,
    Status,
    SuiteEntry,
    SuiteReport,
    read_checks,
    read_profile_checks,
    read_status,
    read_suite_report,
)

SUITE = "scim2-test-suite"
MAX_REPORT_BYTES = 4 * 1024 * 1024

# WHY: The run's tokens are checked by value; RFC 7644 examples in the suite report quote placeholder bearer
# headers, so the header text alone is not a leak.
SECRET_MARKERS = ("PRIVATE KEY-----", "BEGIN CERTIFICATE")


class GateSettings(TypedDict):
    """The part of gate/settings.json this script reads."""

    nonce: str
    tokens: dict[str, str]
    secrets: NotRequired[list[str]]


@dataclass(frozen=True)
class RunResults:
    """The evaluated results of a run: the check table, every row and the results of scim2/test-suite."""

    report: CheckReport
    rows: list[Row]
    suite: SuiteReport
    suite_status: Status
    known: DeviationFile

    @property
    def failed_profile_checks(self) -> list[ProfileCheckResult]:
        """The profile checks that did not pass."""
        return [check for check in self.report.profile_checks if check["result"] != "PASS"]

    @property
    def aborted(self) -> list[str]:
        """The testers that ended without a result."""
        tools = [run.tool for run in self.report.runs if not run.total]

        return tools if any(suite_rows(self.suite)) else [*tools, SUITE]


def suite_rows(suite: SuiteReport) -> list[Row]:
    """Return the evaluated requirements of scim2/test-suite."""
    groups = ((suite.get("passed"), "PASS"), (suite.get("failures"), "FAIL"), (suite.get("warnings"), "WARN"))

    return [Row(SUITE, ident, result) for entries, result in groups for ident in suite_idents(entries)]


def suite_idents(entries: Iterable[SuiteEntry] | None) -> list[str]:
    """Return the requirement IDs of a list in the report of scim2/test-suite."""
    return [entry["id"] for entry in entries or []]


def redacted(check: Check, secrets: Iterable[str]) -> Check:
    """Return the check without run secrets in its message."""
    message = check.message
    for secret in secrets:
        message = message.replace(secret, "[redacted]")

    return dataclasses.replace(check, message=message)


def evaluate(root: Path, nonce: str, secrets: Sequence[str]) -> RunResults:
    """Read every result of the run and compare it with the known deviations."""
    statuses = {tool: read_status(root, tool, nonce) for tool in TOOLS}
    known = read_deviation_file(Path(__file__).with_name("known-deviations.json"))
    profile_checks = read_profile_checks(root, nonce)
    checks = [redacted(check, secrets) for check in read_checks(root)]
    suite = read_suite_report(root)

    # WHY: scim2/test-suite brings its own HTML report; the check table shows every other tester.
    runs = [
        ToolRun(
            tool=tool,
            version=status["version"],
            exit_code=status["exitCode"],
            counts=Counter(check.result for check in checks if check.tool == tool),
            note=status.get("note", ""),
        )
        for tool, status in statuses.items()
        if tool != SUITE
    ]

    info = RunInfo(
        commit=os.environ.get("DOKA_SCIM_COMMIT") or "unknown",
        version=os.environ.get("DOKA_SCIM_VERSION") or "working tree",
        profile=profile_checks["profile"],
        generated=datetime.datetime.now(datetime.UTC).strftime("%Y-%m-%d %H:%M UTC"),
    )

    rows = [*(Row(check.tool, check.ident, check.result) for check in checks), *suite_rows(suite)]
    deviations = match_deviations(rows, known_entries(known), read_passing_checks(info.profile), info.profile)

    report = CheckReport(info, runs, checks, profile_checks["checks"], deviations)

    return RunResults(report, rows, suite, statuses[SUITE], known)


def write_pages(root: Path, results: RunResults, secrets: Sequence[str]) -> None:
    """Write the HTML reports and check that they are safe to publish."""
    suite_page = root / SUITE / "scim-compliance.html"
    if not suite_page.is_file():
        raise RunError("scim2/test-suite wrote no HTML report; see its website.log")

    pages = {
        "scim-conformance-checks.html": render_check_report(results.report),
        "scim-compliance.html": annotate_suite_report(
            suite_page.read_text(encoding="utf-8"), results.report.deviations
        ),
        "scim-expected-deviations.html": render_reason_report(results.known, results.report.info),
    }

    folder = root / "html"
    folder.mkdir(exist_ok=True)
    for old in folder.iterdir():
        old.unlink()

    for name, page in pages.items():
        check_public(name, page, secrets)
        (folder / name).write_text(page, encoding="utf-8")


def check_public(name: str, page: str, secrets: Iterable[str]) -> None:
    """Fail when a report is too large, loads remote content or contains run secrets."""
    if len(page.encode()) > MAX_REPORT_BYTES:
        raise RunError(f"{name} is larger than 4 MiB")

    if re.search(r'<(?:script|link|img|iframe)[^>]+(?:src|href)\s*=\s*["\']?https?:', page, re.IGNORECASE):
        raise RunError(f"{name} loads remote content")

    if any(secret in page for secret in (*secrets, *SECRET_MARKERS)):
        raise RunError(f"{name} contains run material that must not be published")


def summary_document(results: RunResults) -> dict[str, object]:
    """Return the content of summary.json."""
    report, suite, deviations = results.report, results.suite, results.report.deviations

    return {
        "meta": dataclasses.asdict(report.info),
        "runs": {
            run.tool: {
                "version": run.version,
                "exitCode": run.exit_code,
                "total": run.total,
                "counts": run.counts,
                "note": run.note,
            }
            for run in report.runs
        },
        "suite": {
            "version": results.suite_status["version"],
            "exitCode": results.suite_status["exitCode"],
            "requirements": {
                "failures": len(suite_idents(suite.get("failures"))),
                "warnings": len(suite_idents(suite.get("warnings"))),
                "passed": len(suite_idents(suite.get("passed"))),
                "untested": len(suite_idents(suite.get("untested"))),
            },
            "coverage": suite.get("coverage"),
            "failures": suite_idents(suite.get("failures")),
        },
        "profileChecks": report.profile_checks,
        "notPassing": [
            {"tool": check.tool, "check": check.name, "result": check.result, "message": check.message}
            for check in report.checks
            if check.result not in ("PASS", "SKIP")
        ],
        "skipped": [
            {"tool": check.tool, "check": check.name, "message": check.message}
            for check in report.checks
            if check.result == "SKIP"
        ],
        "untested": suite_idents(suite.get("untested")),
        "knownDeviations": {
            "expected": [
                {key: entry[key] for key in ("tester", "check", "result", "category")} for entry in deviations.expected
            ],
            "unlisted": deviations.unlisted,
            "stale": deviations.stale,
        },
        "passing": {
            tool: [row.ident for row in results.rows if row.tool == tool and row.result == "PASS"] for tool in TOOLS
        },
        "vanished": [{"tool": tool, "check": check} for tool, check in deviations.vanished],
    }


def summary_lines(results: RunResults) -> list[str]:
    """Return the lines of summary.txt."""
    report, deviations = results.report, results.report.deviations
    failed = results.failed_profile_checks
    evaluated = suite_rows(results.suite)
    untested = suite_idents(results.suite.get("untested"))
    passed = [(run.tool, run.counts.get("PASS", 0), run.total) for run in report.runs]
    passed.append((SUITE, sum(row.result == "PASS" for row in evaluated), len(evaluated)))
    lines = [f"profile {report.info.profile}: {len(report.profile_checks)} checks, {len(failed)} failed"]
    lines += [f"  FAIL profile {check['check']}: {check['observed']}" for check in failed]
    for tool, good, total in passed:
        known = sum(entry["tester"] == tool for entry in deviations.expected)
        new = sum(row["tool"] == tool for row in deviations.unlisted)
        lines.append(f"{tool}: {good} of {total} passed, {known} known deviations, {new} new")

    if untested:
        lines.append(f"{SUITE}: {len(untested)} untested")

    lines.append(
        f"known deviations: {len(deviations.expected)} non-passing rows listed as expected, "
        f"{len(deviations.unlisted)} not listed, {len(deviations.stale)} stale entries"
    )

    for row in deviations.unlisted:
        listed = f" (listed as {row['listed']})" if row["listed"] else ""
        lines.append(f"  UNLISTED {row['tool']} {row['check']} {row['result']}{listed}")

    lines += [
        f"  STALE {row['tool']} {row['check']} listed {row['listed']}, observed {row['observed']}"
        for row in deviations.stale
    ]

    lines += [f"  MISSING {tool} {check} passed before and left no result" for tool, check in deviations.vanished]
    if deviations.unrecorded:
        lines.append(f"{len(deviations.unrecorded)} passing checks are not in passing-checks.json yet")

    lines += [f"ABORTED {tool}: no result; the run is not usable" for tool in results.aborted]
    if failed:
        lines.append("PROFILE NOT IN PLACE: a profile check failed; the run is not usable")

    if deviations.unlisted:
        lines.append("NOT JUDGED: fix Doka.Scim or list the UNLISTED rows with their reason; the run fails until then")

    return lines


def main() -> None:
    """Build the reports and the summary; exit 1 when the run is not usable or has unlisted or missing rows."""
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("results", type=Path)
    root = parser.parse_args().results
    settings: GateSettings = json.loads(Path("/gate/settings.json").read_text())
    secrets = [*settings["tokens"].values(), *settings.get("secrets", [])]
    try:
        results = evaluate(root, settings["nonce"], secrets)
        write_pages(root, results, secrets)
    except RunError as error:
        sys.exit(f"report: {error}")

    (root / "summary.json").write_text(json.dumps(summary_document(results), indent=2))
    summary = "\n".join(summary_lines(results))
    (root / "summary.txt").write_text(summary + "\n")
    print(summary)

    # WHY: The reports show these cases, but a run with one of them must not pass.
    deviations = results.report.deviations
    if results.aborted or results.failed_profile_checks or deviations.unlisted or deviations.vanished:
        sys.exit(1)


if __name__ == "__main__":
    main()
