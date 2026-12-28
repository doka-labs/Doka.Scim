"""Read the raw results of the external testers and the profile check into one form.

Why Python: the results are JUnit XML, JSON and JSON lines, and one source catalog is Python code; the standard
library reads all of them.
"""

import ast
import json
import re
import xml.etree.ElementTree as ET
from collections import defaultdict
from dataclasses import dataclass
from pathlib import Path
from typing import Any, NotRequired, TypedDict

RFC_SECTION = re.compile(r"RFC\s*(\d{4})\s+Section\s+([0-9.]+)")
SPEC_REF = re.compile(r'@SpecRef\("([^"]+)"\)')
REQUIREMENT_ID = re.compile(r"^(RFC\d{4}-[0-9.]+-(?:imp-)?[0-9a-f]+)[: ]")
FEATURE = re.compile(r'^\s*def\s+"((?:[^"\\]|\\.)*)"\s*\(')
SUREFIRE_RESULTS = (("failure", "FAIL"), ("error", "ERROR"), ("skipped", "SKIP"))
SCIM2_TESTER_RESULTS = {"PASSED": "PASS", "FAILED": "FAIL", "WARNING": "WARN", "SKIPPED": "SKIP"}


class RunError(Exception):
    """The results of the run are incomplete or unsafe to publish."""


class Status(TypedDict):
    """The part of status.json the report reads; run-tester.sh writes it for each tester."""

    nonce: str
    version: str
    exitCode: int
    note: NotRequired[str]


class ProfileCheckResult(TypedDict):
    """One check of check_profile.py."""

    check: str
    result: str
    observed: str


class ProfileChecks(TypedDict):
    """The content of profile-check.json."""

    nonce: str
    profile: str
    checks: list[ProfileCheckResult]


class SuiteEntry(TypedDict):
    """A requirement in the JSON report of scim2/test-suite."""

    id: str
    summary: str
    rfc: int
    section: str
    message: NotRequired[str]


class SuiteReport(TypedDict, total=False):
    """The JSON report of scim2/test-suite; Go writes an empty list as null."""

    passed: list[SuiteEntry] | None
    failures: list[SuiteEntry] | None
    warnings: list[SuiteEntry] | None
    untested: list[SuiteEntry] | None
    coverage: Any


@dataclass(frozen=True)
class Reference:
    """A requirement a check names: the tester's requirement ID and the RFC section, each empty when unknown."""

    ident: str
    rfc: str
    section: str


@dataclass(frozen=True)
class Check:
    """One result of a tester."""

    tool: str
    name: str
    result: str
    message: str
    references: tuple[Reference, ...] = ()

    @property
    def ident(self) -> str:
        """The stable ID of the check: the requirement ID where the tester has one, the tool's own name otherwise."""
        if self.tool == "scim2-test-suite":
            return self.name.partition(": ")[0]

        if self.tool == "scim-validator" and (match := REQUIREMENT_ID.match(self.name.split(": ", 1)[-1])):
            return match[1]

        return self.name


def read_status(root: Path, tool: str, nonce: str) -> Status:
    """Return the status a tester wrote; it must exist and belong to this run."""
    path = root / tool / "status.json"
    if not path.is_file():
        raise RunError(f"{tool} left no status.json; the tester did not finish")

    status: Status = json.loads(path.read_text())
    if status.get("nonce") != nonce:
        raise RunError(f"{tool} status.json belongs to another run")

    return status


def read_profile_checks(root: Path, nonce: str) -> ProfileChecks:
    """Return the results of check_profile.py; they must exist and belong to this run."""
    path = root / "profile-check/profile-check.json"
    if not path.is_file():
        raise RunError("check-profile left no profile-check.json; the profile was not checked")

    checks: ProfileChecks = json.loads(path.read_text())
    if checks.get("nonce") != nonce:
        raise RunError("profile-check.json belongs to another run")

    return checks


def read_suite_report(root: Path) -> SuiteReport:
    """Return the JSON report of scim2/test-suite; it must exist for the interactive report."""
    path = root / "scim2-test-suite/compliance-report.json"
    if not path.is_file() or not path.stat().st_size:
        raise RunError("scim2/test-suite wrote no JSON report; see its go-test.log")

    return json.loads(path.read_text(encoding="utf-8"))


def suite_checks(suite: SuiteReport) -> list[Check]:
    """Return the evaluated requirements of scim2/test-suite."""
    groups = ((suite.get("passed"), "PASS"), (suite.get("failures"), "FAIL"), (suite.get("warnings"), "WARN"))

    return [
        Check(
            tool="scim2-test-suite",
            name=f"{entry['id']}: {entry['summary']}",
            result=result,
            message=short(entry.get("message", "")),
            references=(Reference(entry["id"], str(entry["rfc"]), entry["section"]),),
        )
        for entries, result in groups
        for entry in entries or []
    ]


def read_checks(root: Path) -> list[Check]:
    """Return the checks of every tester that has no report of its own."""
    return [*scim_validator_checks(root), *scim2_tester_checks(root), *okta_checks(root)]


def scim_validator_checks(root: Path) -> list[Check]:
    """Read the Surefire XML of scim-validator."""
    catalog = ValidatorCatalog(root / "scim-validator/catalog")
    checks: list[Check] = []
    for path in sorted((root / "scim-validator/junit").glob("TEST-*.xml")):
        for case in ET.parse(path).getroot().iter("testcase"):
            name = case.get("name", "")
            specification = case.get("classname", "")
            result, text = surefire_result(case)
            checks.append(
                Check(
                    tool="scim-validator",
                    name=f"{specification}: {name}" if specification else name,
                    result=result,
                    message=validator_message(result, text),
                    references=catalog.references(name),
                )
            )

    return checks


def scim2_tester_checks(root: Path) -> list[Check]:
    """Read the JSON lines of scim2-tester."""
    references = scim2_tester_catalog(root / "scim2-tester/catalog")

    return [
        Check(
            tool="scim2-tester",
            name=item["id"],
            result=scim2_tester_result(item["outcome"]),
            message=short(f"{item['status']}: {item.get('reason') or ''}".rstrip(": "), 300),
            references=references.get(item["title"], ()),
        )
        for item in read_json_lines(root / "scim2-tester/results.jsonl")
    ]


def scim2_tester_result(outcome: str) -> str:
    """Return the result of a scim2-tester outcome; an outcome this script does not know keeps its name."""
    return SCIM2_TESTER_RESULTS.get(outcome, outcome)


def okta_checks(root: Path) -> list[Check]:
    """Read the JSON lines of okta_spec_test.py; the test names no RFC sections."""
    return [
        Check(
            tool="okta-spec-test",
            name=item["check"],
            result=item["result"],
            message=short(f"HTTP {item['status']}: " + "; ".join(item["failed"]) if item["failed"] else "", 300),
        )
        for item in read_json_lines(root / "okta-spec-test/results.jsonl")
    ]


def read_json_lines(path: Path) -> list[dict[str, Any]]:
    """Return the objects of a JSON lines file; a missing file has none, which the report shows as aborted."""
    if not path.is_file():
        return []

    return [json.loads(line) for line in path.read_text(encoding="utf-8").splitlines() if line.strip()]


class ValidatorCatalog:
    """The requirement IDs of each scim-validator feature and the RFC section of each ID."""

    def __init__(self, folder: Path) -> None:
        """Read the Groovy sources and the requirement table that run-tester.sh copied."""
        self._features: defaultdict[str, list[str]] = defaultdict(list)
        self._sections: dict[str, tuple[str, str]] = {}
        for source in sorted(folder.glob("*.groovy")):
            self._read_features(source.read_text(encoding="utf-8"))

        table = folder / "TEST_SPEC_MAP.md"
        if table.is_file():
            self._read_sections(table.read_text(encoding="utf-8"))

    def references(self, name: str) -> tuple[Reference, ...]:
        """Return the RFC references of a test case."""
        references: list[Reference] = []
        for ident in dict.fromkeys(self._requirement_ids(name)):
            rfc, section = self._sections.get(ident, ("", ""))
            references.append(Reference(ident, rfc, section))

        return tuple(references)

    def _read_features(self, source: str) -> None:
        """Collect the @SpecRef annotations that precede each feature."""
        pending: list[str] = []
        for line in source.splitlines():
            pending += SPEC_REF.findall(line)
            if match := FEATURE.match(line):
                self._features[match[1].replace('\\"', '"')] += pending
                pending = []

    def _read_sections(self, table: str) -> None:
        """Read the RFC number and the section of each requirement from the Markdown table."""
        for line in table.splitlines():
            cells = [cell.strip() for cell in line.strip().strip("|").split("|")]
            if len(cells) >= 6 and cells[0].startswith("RFC"):
                self._sections[cells[0]] = (cells[4], re.sub(r"^\[([^\]]+)\].*$", r"\1", cells[5]))

    def _requirement_ids(self, name: str) -> list[str]:
        """Return the requirement IDs of a test case."""
        # WHY: Spock adds a suffix to the feature name of an unrolled case, so the longest prefix names the feature.
        feature = name if name in self._features else max(filter(name.startswith, self._features), key=len, default="")
        if idents := self._features.get(feature):
            return idents

        # WHY: Every feature name starts with its requirement ID, which serves when the source names no @SpecRef.
        match = REQUIREMENT_ID.match(name)

        return [match[1]] if match else []


def scim2_tester_catalog(folder: Path) -> dict[str, tuple[Reference, ...]]:
    """Map each scim2-tester checker function to the RFC sections its documentation quotes."""
    references: dict[str, tuple[Reference, ...]] = {}
    for source in sorted(folder.glob("*.py")):
        for node in ast.walk(ast.parse(source.read_text(encoding="utf-8"))):
            if isinstance(node, ast.FunctionDef):
                found = RFC_SECTION.findall(ast.get_docstring(node) or "")
                references[node.name] = tuple(
                    dict.fromkeys(Reference("", rfc, section.rstrip(".")) for rfc, section in found)
                )

    return references


def surefire_result(case: ET.Element) -> tuple[str, str]:
    """Return the result of a JUnit test case and the text of its failure, error or skip."""
    for tag, result in SUREFIRE_RESULTS:
        node = case.find(tag)
        if node is not None:
            return result, node.get("message") or node.text or ""

    return "PASS", ""


def validator_message(result: str, text: str) -> str:
    """Return the failed condition and the HTTP status of a validator result, without response content.

    Spock prints a bare "Condition not satisfied:" first, the condition on the next line and the evaluated values
    below it. The values and the captured response carry generated data and bodies, so the cell keeps only the
    condition, the validator's own explanation, and the status and scimType decoded from the captured response.
    """
    if not text:
        return ""

    if result == "SKIP":
        return short(text.splitlines()[0])

    lines = [line.strip() for line in text.splitlines() if line.strip()]
    condition = lines[:2] if lines and lines[0].startswith("Condition") else lines[:1]
    explanation = next(filter(re.compile(r"RFC \d{4} [0-9.]+:").match, lines), None)
    parts = condition if explanation is None else [*condition, without_response_data(explanation)]
    response = captured_response(text)

    return short(" ".join(parts) + (f" [{response}]" if response else ""), 300)


def without_response_data(explanation: str) -> str:
    """Return an explanation of the validator up to a quoted response body, with generated addresses replaced."""
    return re.sub(r"[^\s'\"]+@[^\s'\"]+", "<address>", explanation.split("{", 1)[0]).rstrip(" :")


def captured_response(text: str) -> str:
    """Return the HTTP status and the scimType of the response a failure message captured."""
    bodies = [
        bytes(int(value) for value in match.split(",") if value.strip()).decode("utf-8", "replace")
        for match in re.findall(r"content=\[([0-9, ]+)\]", text)
    ]

    decoded = " ".join(bodies)
    status = re.search(r'"status":\s*"?(\d{3})', decoded) or re.search(r"status:(\d{3})", text)
    scim_type = re.search(r'"scimType":\s*"(\w+)"', decoded) or re.search(r"scimType:(\w+)", text)
    parts = [f"HTTP {status[1]}" if status else "", f"scimType {scim_type[1]}" if scim_type else ""]

    return ", ".join(filter(None, parts))


def short(text: str, limit: int = 200) -> str:
    """Return text on one line, shortened for a table cell."""
    line = " ".join(text.split())

    return line if len(line) <= limit else line[: limit - 3] + "..."
