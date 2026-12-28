"""Render the report of a conformance run that lists the checks of every tester.

Why Python: report.py uses it; the pages are self-contained text and need no template library.
"""

import html
from collections import Counter
from collections.abc import Collection, Iterable, Mapping, Sequence
from dataclasses import dataclass

from capabilities import Capability, by_capability
from known_deviations import CATEGORY_TITLES, Deviations, Entry
from page_style import STYLE
from tester_results import Check, ProfileCheckResult, Reference, short

RESULTS = ("PASS", "FAIL", "ERROR", "WARN", "SKIP")
TABLE_END = "</tbody></table></div>"

type Reasons = Mapping[tuple[str, str, str], Entry]

SCRIPT = """
(function () {
  var tool = document.getElementById('tool'), result = document.getElementById('result'),
      reason = document.getElementById('reason'),
      text = document.getElementById('text'), rows = document.querySelectorAll('#checks tbody tr'),
      shown = document.getElementById('shown');
  function apply() {
    var n = 0, needle = text.value.toLowerCase();
    rows.forEach(function (row) {
      var visible = (!tool.value || row.dataset.tool === tool.value)
        && (!result.value || row.dataset.result === result.value)
        && (!reason.value || row.dataset.reason === reason.value)
        && (!needle || row.textContent.toLowerCase().indexOf(needle) >= 0);
      row.hidden = !visible;
      if (visible) { n++; }
    });
    shown.textContent = n + ' of ' + rows.length + ' checks shown';
  }
  [tool, result, reason, text].forEach(function (input) { input.addEventListener('input', apply); });
  apply();
}());
"""


@dataclass(frozen=True)
class Tool:
    """The display name and the home page of a tester."""

    name: str
    url: str


TOOLS = {
    "scim-validator": Tool("scimsandbox/scim-validator", "https://github.com/scimsandbox/scim-validator"),
    "scim2-tester": Tool("scim2-tester via scim2-cli", "https://github.com/python-scim/scim2-tester"),
    "scim2-test-suite": Tool("scim2/test-suite", "https://github.com/scim2/test-suite"),
    "okta-spec-test": Tool(
        "Okta SCIM 2.0 spec test",
        "https://developer.okta.com/docs/guides/scim-provisioning-integration-prepare/main/",
    ),
}


@dataclass(frozen=True)
class RunInfo:
    """What the report says about the run as a whole."""

    commit: str
    version: str
    profile: str
    generated: str


@dataclass(frozen=True)
class ToolRun:
    """The outcome of one tester in the check table."""

    tool: str
    version: str
    exit_code: int
    counts: dict[str, int]
    note: str

    @property
    def total(self) -> int:
        """The number of results the tester produced."""
        return sum(self.counts.values())


@dataclass(frozen=True)
class CheckReport:
    """Everything the page shows; requirements are the checks of scim2/test-suite."""

    info: RunInfo
    runs: Sequence[ToolRun]
    checks: Sequence[Check]
    requirements: Sequence[Check]
    profile_checks: Sequence[ProfileCheckResult]
    deviations: Deviations


def render_check_report(report: CheckReport) -> str:
    """Return the self-contained page: results by tester and capability, the reasons and every single check."""
    checks = [*report.checks, *report.requirements]
    info = report.info
    reasons = {(entry["tester"], entry["check"], entry["result"]): entry for entry in report.deviations.expected}
    parts = [
        "<!DOCTYPE html>",
        '<html lang="en"><head><meta charset="utf-8">',
        '<meta name="viewport" content="width=device-width, initial-scale=1">',
        "<title>SCIM conformance checks</title>",
        f"<style>{STYLE}</style></head><body>",
        "<h1>SCIM conformance checks</h1>",
        f"<p>Four independent testers send SCIM requests to a running host of Doka.Scim {html.escape(info.version)} "
        f"with MariaDB, here with the <strong>{html.escape(info.profile)}</strong> profile.</p>",
        *render_unexpected(report.deviations, TOOLS),
        *render_cards(checks, reasons),
        render_status(checks, reasons),
        "<h2>Results by capability</h2>",
        '<p class="note">Open a capability to see its checks. Each one that did not pass shows whether it is '
        "explained.</p>",
        *(render_capability(capability, checks, reasons) for capability, checks in by_capability(checks)),
        *render_reasons(checks, reasons),
        *render_profile(report.profile_checks),
        *render_checks(checks, reasons),
        *render_runs(report),
        f"<script>{SCRIPT}</script></body></html>",
    ]

    return "\n".join(parts)


def render_bar(counts: Counter[str]) -> str:
    """Return a bar with the shares of passed, not passed and skipped checks, and its legend with the numbers."""
    skipped = counts["SKIP"]
    shares = (
        ("good", "passed", counts["PASS"]),
        ("open", "not passed", counts.total() - counts["PASS"] - skipped),
        ("skip", "skipped", skipped),
    )

    parts = "".join(f'<i class="{kind}" style="flex:{count}"></i>' for kind, _, count in shares if count)
    legend = "".join(f'<span class="{kind}">{count} {label}</span>' for kind, label, count in shares if count)

    return f'<div class="bar" aria-hidden="true">{parts}</div><div class="legend">{legend}</div>'


def reason_of(check: Check, reasons: Reasons) -> Entry | None:
    """Return the reviewed reason of a check that did not pass."""
    return reasons.get((check.tool, check.ident, check.result))


def render_status(checks: Iterable[Check], reasons: Reasons) -> str:
    """Return the statement how many of the checks that did not pass have an explanation."""
    others = [check for check in checks if check.result != "PASS"]
    missing = sum(reason_of(check, reasons) is None for check in others)
    if missing:
        return (
            f'<p class="status missing"><strong>{missing} of {len(others)} checks that did not pass or were skipped '
            "have no explanation yet.</strong> They count as possible defects of Doka.Scim.</p>"
        )

    return (
        f'<p class="status"><strong>All {len(others)} checks that did not pass or were skipped are explained.</strong> '
        "Each one was compared with the RFC text and links to its explanation.</p>"
    )


def render_cards(checks: Sequence[Check], reasons: Reasons) -> list[str]:
    """Return one card per tester with its results."""
    cards = [
        render_card(tool, [check for check in checks if check.tool == key], reasons) for key, tool in TOOLS.items()
    ]

    return ['<div class="cards">', *cards, "</div>"]


def render_card(tool: Tool, checks: Sequence[Check], reasons: Reasons) -> str:
    """Return the card of one tester; a tester without a result is shown as aborted."""
    if not checks:
        return f'<div class="card"><h3>{html.escape(tool.name)}</h3><p class="banner">No result</p></div>'

    counts = Counter(check.result for check in checks)
    others = [check for check in checks if check.result != "PASS"]
    explained = sum(reason_of(check, reasons) is not None for check in others)
    state = "explained" if explained == len(others) else "missing"
    note = f'<p class="note {state}">{explained} of {len(others)} explained</p>' if others else ""

    return (
        f'<div class="card"><h3>{link(tool.url, tool.name)}</h3><div class="figure">{counts["PASS"]} '
        f"<small>of {len(checks)} passed</small></div>{render_bar(counts)}{note}</div>"
    )


def render_capability(capability: Capability, checks: Sequence[Check], reasons: Reasons) -> str:
    """Return the section of a capability: its passed checks, then the others with their reason."""
    groups = (
        ("Passed", "good", [check for check in checks if check.result == "PASS"]),
        ("Not passed", "open", [check for check in checks if check.result not in ("PASS", "SKIP")]),
        ("Skipped by the tester", "skip", [check for check in checks if check.result == "SKIP"]),
    )

    body = "".join(
        f'<h4>{title}</h4><ul class="checks">'
        + "".join(f'<li class="{kind}">{render_name(check, reasons)}</li>' for check in group)
        + "</ul>"
        for title, kind, group in groups
        if group
    )

    return (
        f'<details><summary><span><b>{html.escape(capability.title)}</b><span class="note">'
        f'{html.escape(capability.summary)}</span></span><span class="result">'
        f"{render_bar(Counter(check.result for check in checks))}</span></summary>"
        f'<div class="body">{body}</div></details>'
    )


def render_name(check: Check, reasons: Reasons) -> str:
    """Return the name of a check and, when it did not pass, its explanation."""
    name = html.escape(readable_name(check))

    return name if check.result == "PASS" else f"{name}<em>{render_judgment(check, reasons)}</em>"


def render_judgment(check: Check, reasons: Reasons) -> str:
    """Return whether a check that did not pass is explained, with the link to the explanation."""
    entry = reason_of(check, reasons)
    if entry is None:
        return '<span class="tag missing">Not explained</span>'

    return f'<span class="tag explained">Explained</span> <a href="#{entry["cause"]}">{html.escape(entry["title"])}</a>'


def render_reasons(checks: Iterable[Check], reasons: Reasons) -> list[str]:
    """Return every explanation with the checks it covers, the most frequent one first."""
    groups: dict[str, list[Check]] = {}
    entries: dict[str, Entry] = {}
    for check in checks:
        if entry := reason_of(check, reasons):
            groups.setdefault(entry["cause"], []).append(check)
            entries[entry["cause"]] = entry

    ordered = sorted(groups, key=lambda cause: -len(groups[cause]))

    return [
        "<h2>Explanations</h2>",
        '<p class="note">Why checks did not pass or were skipped. The report of the checks that do not pass quotes the '
        "RFC text and names the sources.</p>",
        *(render_reason(entries[cause], groups[cause]) for cause in ordered),
    ]


def render_reason(entry: Entry, checks: Sequence[Check]) -> str:
    """Return one explanation with its kind and the checks it covers."""
    rows = "".join(
        f'<li class="{"skip" if check.result == "SKIP" else "open"}">{html.escape(readable_name(check))}'
        f"<em>{html.escape(TOOLS[check.tool].name)}</em></li>"
        for check in checks
    )

    count = f"{len(checks)} check" if len(checks) == 1 else f"{len(checks)} checks"

    return (
        f'<section class="reason" id="{entry["cause"]}"><h3>{html.escape(entry["title"])} '
        f'<span class="tag">{html.escape(CATEGORY_TITLES[entry["category"]])}</span></h3>'
        f"<p>{html.escape(entry['reason'])}</p>"
        f'<details class="covered"><summary>{count}</summary><ul class="checks">{rows}</ul></details></section>'
    )


def readable_name(check: Check) -> str:
    """Return the name of a check without the class and the requirement ID a tester puts before it."""
    if check.tool == "scim2-tester":
        name, _, target = check.name.partition("[")

        return name.replace("_", " ").capitalize() + (f": {target.rstrip(']').replace('][', ', ')}" if target else "")

    return check.name.rpartition(f"{check.ident}: ")[2] or check.name


def table_head(*titles: str, attributes: str = "") -> str:
    """Return the start of a table up to its body."""
    cells = "".join(f"<th>{title}</th>" for title in titles)

    return f'<div class="table"><table{attributes}><thead><tr>{cells}</tr></thead><tbody>'


def link(url: str, text: str, title: str = "") -> str:
    """Return a link with escaped text."""
    hint = f' title="{html.escape(title)}"' if title else ""

    return f'<a href="{html.escape(url)}"{hint}>{html.escape(text)}</a>'


def render_profile(checks: Iterable[ProfileCheckResult]) -> list[str]:
    """Return the section of the profile checks, which state what this profile of the host must show."""
    rows = [
        f'<tr><td>{html.escape(check["check"])}</td><td class="{check["result"]}">{check["result"]}</td>'
        f"<td>{html.escape(short(check['observed'], 300))}</td></tr>"
        for check in checks
    ]

    return [
        "<h2>Profile checks</h2>",
        '<p class="note">Checks of this run itself, made before the testers start: what the profile of the '
        "reference host advertises and how it answers an asynchronous request.</p>",
        table_head("Check", "Result", "Observed"),
        *rows,
        TABLE_END,
    ]


def render_runs(report: CheckReport) -> list[str]:
    """Return the section with the origin of the results: the tested commit and the version of each tester."""
    info = report.info
    rows = [
        f"<tr><td>{link(TOOLS[run.tool].url, TOOLS[run.tool].name)}</td>"
        f"<td><code>{html.escape(run.version)}</code></td><td>{html.escape(run.note)}</td></tr>"
        for run in report.runs
    ]

    return [
        "<h2>About this run</h2>",
        f"<p>Commit <code>{html.escape(info.commit)}</code>, generated {html.escape(info.generated)}. Each tester "
        "counts in its own units, so the numbers cannot be added up. A result that does not pass is judged against "
        "the RFC text; one without a judgment fails the run.</p>",
        table_head("Tester", "Version", "Note"),
        *rows,
        TABLE_END,
    ]


def render_unexpected(deviations: Deviations, tools: Collection[str]) -> list[str]:
    """Return banners for non-passing rows missing from the known deviations and for stale entries."""
    unlisted = [f"{row['tool']} {row['check']} {row['result']}" for row in deviations.unlisted if row["tool"] in tools]
    stale = [
        f"{row['tool']} {row['check']} listed {row['listed']}, observed {row['observed']}"
        for row in deviations.stale
        if row["tool"] in tools
    ]

    return [
        *render_banner("non-passing results are not listed as expected", unlisted),
        *render_banner("expected entries no longer match the run", stale),
        *render_banner(
            "checks that passed before left no result",
            [f"{tool} {check}" for tool, check in deviations.vanished if tool in tools],
        ),
    ]


def render_banner(problem: str, rows: Sequence[str]) -> list[str]:
    """Return a banner that counts and names the rows, or nothing without rows."""
    if not rows:
        return []

    return [f'<p class="banner">{len(rows)} {problem}: {"; ".join(map(html.escape, rows))}</p>']


def render_checks(checks: Iterable[Check], reasons: Reasons) -> list[str]:
    """Return the filters and the table with every check of the testers."""
    tool_options = "".join(f'<option value="{key}">{html.escape(tool.name)}</option>' for key, tool in TOOLS.items())
    result_options = "".join(f'<option value="{result}">{result}</option>' for result in RESULTS)

    return [
        '<h2>Every check</h2><div class="filters">'
        f'<label>Tester <select id="tool"><option value="">all</option>{tool_options}</select></label>'
        f'<label>Result <select id="result"><option value="">all</option>{result_options}</select></label>'
        '<label>Explanation <select id="reason"><option value="">all</option><option value="yes">explained</option>'
        '<option value="no">not explained</option></select></label>'
        '<label>Text <input id="text" type="search"></label><span id="shown" class="note"></span></div>'
        + table_head("Tester", "Check", "Result", "Explanation", "RFC reference", "Message", attributes=' id="checks"'),
        *(render_check(check, reasons) for check in checks),
        TABLE_END,
    ]


def render_check(check: Check, reasons: Reasons) -> str:
    """Return the table row of one check."""
    passed = check.result == "PASS"
    state = "" if passed else "yes" if reason_of(check, reasons) else "no"

    return (
        f'<tr data-tool="{check.tool}" data-result="{check.result}" data-reason="{state}"><td>{check.tool}</td>'
        f'<td>{html.escape(check.name)}</td><td class="{check.result}">{check.result}</td>'
        f"<td>{'' if passed else render_judgment(check, reasons)}</td>"
        f"<td>{render_references(check.references)}</td><td>{html.escape(check.message)}</td></tr>"
    )


def render_references(references: Iterable[Reference]) -> str:
    """Return the RFC reference cell of a check; a reference without a known section shows its ID."""
    links: list[str] = []
    for reference in references:
        if reference.rfc and reference.section:
            url = f"https://www.rfc-editor.org/rfc/rfc{reference.rfc}#section-{reference.section}"
            links.append(link(url, f"RFC {reference.rfc} {reference.section}", reference.ident))
        elif reference.ident:
            links.append(html.escape(reference.ident))

    return "<br>".join(links) or '<span class="none">none given by the tool</span>'
