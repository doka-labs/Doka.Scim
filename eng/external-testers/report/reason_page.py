"""Render why checks of the external testers do not pass: as an HTML report and as the documentation page.

Usage: python3 eng/external-testers/report/reason_page.py

The command writes docs/reference/external-testers.md from known-deviations.json next to this script. report.py
uses the same data for scim-expected-deviations.html, so the page and the report state the same reasons.

Why Python: it shares the data and the page style with report.py and needs only the standard library.
"""

import html
import textwrap
from collections import Counter
from collections.abc import Iterable, Sequence
from dataclasses import dataclass
from pathlib import Path

from known_deviations import DeviationFile, EntryRecord, Quote, ReasonRecord, read_deviation_file
from report_page import STYLE, TOOLS, RunInfo, link, table_head

PROFILES = ("standard", "extended", "entra")

# WHY: The order of the page: what is wrong on the side of a tester comes before what Doka.Scim chose.
CATEGORY_TITLES = {
    "tester-defect": "Defects of a tester",
    "invalid-test-data": "Invalid test data",
    "tester-assumption": "Expectations the RFC does not state",
    "tester-limit": "Limits of a tester",
    "may-not-used": "Optional features not in use",
    "adr-decision": "Decisions of Doka.Scim",
    "environment-tradeoff": "Deliberate settings of the test environment",
}

INTRO = (
    "Four external SCIM testers check the reference host of Doka.Scim. Not every check passes. Each result that does "
    "not pass is judged against the RFC text and listed here with its reason. A result without an entry counts as "
    "a possible defect of Doka.Scim until it is judged."
)

PROFILE_NOTE = (
    "The testers run against three profiles of the host. The standard profile answers synchronously. The extended "
    "profile also offers asynchronous requests, security events and a required extension on Group. The entra profile "
    "is the standard profile with clients that use the Entra compatibility profile. A check can appear in several "
    "profiles, so the columns cannot be added up."
)

MEASUREMENT_NOTE = (
    "Each reason also states what was measured on 2026-12-22. Corrected copies of the testers and an intermediary "
    "between tester and host changed only the test data or the defects named here. Some checks ran against a variant "
    "of the host. That variant publishes the two documentation links, lets the client write externalId on "
    "TestResource and allows password comparisons. "
    "The copies and the variant are not part of this repository. An own request shows how the provider behaves; "
    "whether that is right follows from the quoted RFC text."
)

COVERAGE_NOTE = (
    "The testers cover RFC 7642, RFC 7643, RFC 7644, RFC 9865 and RFC 9967, each of them only in part. None of them "
    "checks the Device and EndpointApp resources of RFC 9944."
)


@dataclass(frozen=True)
class Cause:
    """A reason with every check it explains."""

    ident: str
    record: ReasonRecord
    entries: Sequence[EntryRecord]

    def count(self, profile: str) -> int:
        """Return the number of checks the reason explains in a profile."""
        return sum(profile in entry["profiles"] for entry in self.entries)


@dataclass(frozen=True)
class Category:
    """A kind of cause with its reasons, the most frequent one first."""

    title: str
    meaning: str
    causes: Sequence[Cause]

    def count(self, profile: str) -> int:
        """Return the number of checks of the category in a profile."""
        return sum(cause.count(profile) for cause in self.causes)


def read_categories(document: DeviationFile) -> list[Category]:
    """Group the known deviations by category and reason; a category without a reason is left out."""
    causes = [
        Cause(ident, record, [entry for entry in document["entries"] if entry["reason"] == ident])
        for ident, record in document["reasons"].items()
    ]

    causes.sort(key=lambda cause: (-len(cause.entries), cause.ident))
    grouped = [
        Category(title, document["categories"][name], [cause for cause in causes if cause.record["category"] == name])
        for name, title in CATEGORY_TITLES.items()
    ]

    return [category for category in grouped if category.causes]


def checks_by_tester(cause: Cause) -> list[tuple[str, str, str, list[str]]]:
    """Return tester, result, profiles and check IDs for each combination a reason explains."""
    groups: dict[tuple[str, str, str], list[str]] = {}
    for entry in cause.entries:
        profiles = enumerate_words([profile for profile in PROFILES if profile in entry["profiles"]])
        groups.setdefault((entry["tester"], entry["result"], profiles), []).append(entry["check"])

    return [(*key, sorted(checks)) for key, checks in sorted(groups.items())]


def enumerate_words(words: Sequence[str]) -> str:
    """Return the words as a list in a sentence."""
    return " and ".join(filter(None, [", ".join(words[:-1]), words[-1]]))


def table_line(*cells: str) -> str:
    """Return a row of a Markdown table."""
    return "| " + " | ".join(cells) + " |"


def quote_label(quote: Quote) -> str:
    """Return the document, section and lines of an RFC quote."""
    return f"{quote['document']} section {quote['section']}, lines {quote['lines']}"


def plural(count: int, noun: str) -> str:
    """Return the count with its noun."""
    return f"{count} {noun}" if count == 1 else f"{count} {noun}s"


def render_reason_report(document: DeviationFile, info: RunInfo) -> str:
    """Return the self-contained HTML report with every reason."""
    categories = read_categories(document)
    rows = [
        f'<tr><td><a href="#{cause.ident}">{html.escape(cause.record["title"])}</a></td>'
        f"<td>{html.escape(category.title)}</td>" + "".join(f"<td>{cause.count(profile)}</td>" for profile in PROFILES)
        for category in categories
        for cause in category.causes
    ]

    totals = "".join(f"<th>{sum(category.count(profile) for category in categories)}</th>" for profile in PROFILES)
    parts = [
        "<!DOCTYPE html>",
        '<html lang="en"><head><meta charset="utf-8">',
        '<meta name="viewport" content="width=device-width, initial-scale=1">',
        "<title>SCIM checks that do not pass and why</title>",
        f"<style>{STYLE}blockquote{{margin:.5rem 0;padding-left:.75rem;border-left:3px solid #d0d7de}}</style>",
        "</head><body><h1>SCIM checks that do not pass and why</h1>",
        f"<p>Doka.Scim {html.escape(info.version)} at commit <code>{html.escape(info.commit)}</code>, generated "
        f"{html.escape(info.generated)}.</p>",
        f"<p>{INTRO}</p><p>{PROFILE_NOTE}</p><p>{MEASUREMENT_NOTE}</p><p>{COVERAGE_NOTE}</p>",
        '<p class="note">The reports of the individual checks show whether a run matched this list.</p>',
        "<h2>Overview</h2>" + table_head("Reason", "Kind", *(f"Checks, {profile}" for profile in PROFILES)),
        *(row + "</tr>" for row in rows),
        f"<tr><th>All</th><th></th>{totals}</tr></tbody></table>",
    ]

    for category in categories:
        parts.append(f"<h2>{html.escape(category.title)}</h2><p>{html.escape(category.meaning)}</p>")
        parts += [render_cause(cause) for cause in category.causes]

    return "\n".join([*parts, "</body></html>"])


def render_cause(cause: Cause) -> str:
    """Return the HTML section of one reason."""
    record = cause.record
    quotes = "".join(
        f"<blockquote>{html.escape(quote['quote'])}<br>{link(quote['url'], quote_label(quote))}</blockquote>"
        for quote in record["rfc"]
    )

    checks = "".join(
        f"<li>{html.escape(TOOLS[tester].name)}, {result}, {profiles}: {html.escape(', '.join(names))}</li>"
        for tester, result, profiles, names in checks_by_tester(cause)
    )

    notes = [f"Decision record {html.escape(record['adr'])}"] if record["adr"] else []
    notes += [link(record["issue"], "Upstream issue")] if record["issue"] else []
    notes += [f"{link(s['url'], s['title'])} (retrieved {html.escape(s['retrieved'])})" for s in record["sources"]]

    return (
        f'<h3 id="{cause.ident}">{html.escape(record["title"])}</h3><p>{html.escape(record["reason"])}</p>'
        f"<p><strong>Measured:</strong> {html.escape(record['measurement'])}</p>{quotes}"
        f'<ul>{checks}</ul><p class="note">{"; ".join(notes)}</p>'
    )


def render_document(document: DeviationFile, decisions: Path) -> str:
    """Return the documentation page; decisions is the folder with the decision records it links."""
    categories = read_categories(document)
    lines = [
        "# External SCIM testers",
        "",
        *paragraph(INTRO),
        *paragraph(PROFILE_NOTE),
        *paragraph(MEASUREMENT_NOTE),
        *paragraph(
            f"{COVERAGE_NOTE} The [RFC conformance pages](../conformance/README.md) list the tests of Doka.Scim for "
            "every RFC, RFC 9944 included."
        ),
        *paragraph(
            "This page is generated from `eng/external-testers/report/known-deviations.json`. "
            "[Update the known deviations](../guides/testing.md#update-the-known-deviations) describes how to "
            "change it."
        ),
        "## Testers",
        "",
        table_line("Tester", *(f"Checks that do not pass, {profile}" for profile in PROFILES)),
        "| ---" + " | ---:" * len(PROFILES) + " |",
        *tester_rows(document),
        "",
        "## Overview",
        "",
        table_line("Reason", "Kind", *(f"Checks, {profile}" for profile in PROFILES)),
        "| --- | ---" + " | ---:" * len(PROFILES) + " |",
    ]

    for category in categories:
        for cause in category.causes:
            counts = " | ".join(str(cause.count(profile)) for profile in PROFILES)
            lines.append(f"| [{cause.record['title']}](#{cause.ident}) | {category.title} | {counts} |")

    totals = " | ".join(str(sum(category.count(profile) for category in categories)) for profile in PROFILES)
    lines += [f"| All | | {totals} |", ""]
    for category in categories:
        lines += [f"## {category.title}", "", *paragraph(category.meaning)]
        for cause in category.causes:
            lines += document_cause(cause, decisions)

    return "\n".join(lines).rstrip("\n") + "\n"


def tester_rows(document: DeviationFile) -> list[str]:
    """Return one table row per tester with its non-passing checks per profile."""
    counts = Counter((entry["tester"], profile) for entry in document["entries"] for profile in entry["profiles"])

    return [
        f"| [{tool.name}]({tool.url}) | " + " | ".join(str(counts[name, profile]) for profile in PROFILES) + " |"
        for name, tool in TOOLS.items()
    ]


def document_cause(cause: Cause, decisions: Path) -> list[str]:
    """Return the Markdown section of one reason."""
    record = cause.record
    lines = [f'<a id="{cause.ident}"></a>', "", f"### {record['title']}", "", *paragraph(escape(record["reason"]))]
    lines += paragraph(f"**Measured:** {escape(record['measurement'])}")
    for quote in record["rfc"]:
        lines += [*(f"> {line}" for line in wrap(escape(quote["quote"]))), ">"]
        lines += [f"> [{quote_label(quote)}]({quote['url']})", ""]

    for tester, result, profiles, names in checks_by_tester(cause):
        summary = f"{plural(len(names), 'check')} of {TOOLS[tester].name}: {result} in {profiles}"
        lines += ["<details>", f"<summary>{summary}</summary>", "", *(f"- `{name}`" for name in names)]
        lines += ["", "</details>", ""]

    links = [
        f"[{escape(source['title'])}]({source['url']}), retrieved {source['retrieved']}" for source in record["sources"]
    ]
    if record["adr"]:
        links.insert(0, f"Decision: [{record['adr']}](../decisions/{decision_file(decisions, record['adr'])})")

    if record["issue"]:
        links.insert(0, f"Reported to the tester: <{record['issue']}>")

    return [*lines, *(f"- {item}" for item in links), ""]


def decision_file(decisions: Path, ident: str) -> str:
    """Return the file name of a decision record."""
    files = [file.name for file in decisions.glob(f"{ident}-*.md")]
    if len(files) != 1:
        raise ValueError(f"{decisions} has {len(files)} files for {ident} instead of one")

    return files[0]


def escape(text: str) -> str:
    """Escape the characters that Markdown would read as markup."""
    for character in ("\\", "*", "_", "[", "]", "<", "`"):
        text = text.replace(character, f"\\{character}")

    return text


def paragraph(text: str) -> list[str]:
    """Return a wrapped paragraph and the empty line after it."""
    return [*wrap(text), ""]


def wrap(text: str) -> Iterable[str]:
    """Wrap a text at 80 characters without splitting words."""
    return textwrap.wrap(text, 80, break_long_words=False, break_on_hyphens=False)


def main() -> None:
    """Write the documentation page of the checkout this script belongs to."""
    docs = Path(__file__).resolve().parents[3] / "docs"
    document = read_deviation_file(Path(__file__).with_name("known-deviations.json"))
    page = docs / "reference/external-testers.md"
    page.write_text(render_document(document, docs / "decisions"), encoding="ascii")
    print(f"reason_page: wrote {page}")


if __name__ == "__main__":
    main()
