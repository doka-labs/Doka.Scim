"""Render the two reports of a conformance run that show its checks.

Why Python: report.py uses it; the pages are self-contained text and need no template library.
"""

import html
from collections.abc import Collection, Iterable, Sequence
from dataclasses import dataclass

from known_deviations import Deviations, Entry
from tester_results import Check, ProfileCheckResult, Reference, RunError, short

RESULTS = ("PASS", "FAIL", "ERROR", "WARN", "SKIP")

STYLE = """
body{font-family:system-ui,-apple-system,Segoe UI,sans-serif;margin:1.5rem;color:#1b1f24;background:#fff}
h1{font-size:1.5rem;margin:0 0 .5rem}h2{font-size:1.15rem;margin:1.5rem 0 .5rem}
table{border-collapse:collapse;width:100%;font-size:.875rem}
th,td{border:1px solid #d0d7de;padding:.3rem .5rem;text-align:left;vertical-align:top}
th{background:#f6f8fa;position:sticky;top:0}
.PASS{color:#116329}.FAIL,.ERROR{color:#cf222e;font-weight:600}.WARN{color:#9a6700}.SKIP{color:#57606a}
.banner{border:2px solid #cf222e;padding:.5rem .75rem;margin:.75rem 0;color:#cf222e;font-weight:600}
.note{color:#57606a;font-size:.875rem}.none{color:#8c959f}
.filters{display:flex;gap:1rem;flex-wrap:wrap;margin:.5rem 0}
.filters label{font-size:.875rem}
"""

SCRIPT = """
(function () {
  var tool = document.getElementById('tool'), result = document.getElementById('result'),
      text = document.getElementById('text'), rows = document.querySelectorAll('#checks tbody tr'),
      shown = document.getElementById('shown');
  function apply() {
    var n = 0, needle = text.value.toLowerCase();
    rows.forEach(function (row) {
      var visible = (!tool.value || row.dataset.tool === tool.value)
        && (!result.value || row.dataset.result === result.value)
        && (!needle || row.textContent.toLowerCase().indexOf(needle) >= 0);
      row.hidden = !visible;
      if (visible) { n++; }
    });
    shown.textContent = n + ' of ' + rows.length + ' checks shown';
  }
  [tool, result, text].forEach(function (input) { input.addEventListener('input', apply); });
  apply();
}());
"""

SUITE_STYLE = """#known-deviations{font-family:system-ui,sans-serif;font-size:.875rem;margin:1.5rem;padding:1rem;
border:1px solid #d0d7de;background:#fff;color:#1b1f24}
#known-deviations table{border-collapse:collapse;width:100%}
#known-deviations td,#known-deviations th{border:1px solid #d0d7de;padding:.3rem .5rem;text-align:left;
vertical-align:top}
#known-deviations .banner{color:#cf222e;font-weight:600}"""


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
    """Everything the check table shows."""

    info: RunInfo
    runs: Sequence[ToolRun]
    checks: Sequence[Check]
    profile_checks: Sequence[ProfileCheckResult]
    deviations: Deviations


def render_check_report(report: CheckReport) -> str:
    """Return the self-contained page with the profile checks and the checks of every tester in the table."""
    tools = [run.tool for run in report.runs]
    info = report.info
    parts = [
        "<!DOCTYPE html>",
        '<html lang="en"><head><meta charset="utf-8">',
        '<meta name="viewport" content="width=device-width, initial-scale=1">',
        "<title>SCIM conformance checks</title>",
        f"<style>{STYLE}</style></head><body>",
        "<h1>SCIM conformance checks</h1>",
        f"<p>Doka.Scim {html.escape(info.version)} at commit <code>{html.escape(info.commit)}</code>, "
        f"reference host profile <strong>{html.escape(info.profile)}</strong>, generated "
        f"{html.escape(info.generated)}.</p>",
        *render_profile(report.profile_checks),
        '<p class="note">External black-box checks of the reference host with MariaDB, compared with the listed '
        "deviations; a non-passing result that is not listed fails the run. SKIP means the tool did not evaluate the "
        "check, for example because a capability was not discovered; it is not a decision that the requirement does "
        "not apply. Each tool counts in its own units, so the counts of the tools cannot be added up.</p>",
        *render_runs(report.runs),
        *render_unexpected(report.deviations, tools),
        *render_run_notes(report.runs),
        *render_expected(report.deviations.expected, tools),
        *render_checks(report.checks, report.deviations.expected, tools),
        f"<script>{SCRIPT}</script></body></html>",
    ]

    return "\n".join(parts)


def annotate_suite_report(page: str, deviations: Deviations) -> str:
    """Insert the expected, unlisted and stale rows of scim2/test-suite into its own interactive report."""
    head, marker, tail = page.rpartition("</body>")
    if not marker:
        raise RunError("the scim2/test-suite report has no </body>; the expected rows cannot be added")

    tools = ["scim2-test-suite"]
    parts = [
        '<section id="known-deviations">',
        f"<style>{SUITE_STYLE}</style>",
        *render_unexpected(deviations, tools),
        *render_expected(deviations.expected, tools),
        "</section>",
    ]

    return head + "\n".join(parts) + marker + tail


def table_head(*titles: str, attributes: str = "") -> str:
    """Return the start of a table up to its body."""
    cells = "".join(f"<th>{title}</th>" for title in titles)

    return f"<table{attributes}><thead><tr>{cells}</tr></thead><tbody>"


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
        "</tbody></table>",
    ]


def render_runs(runs: Iterable[ToolRun]) -> list[str]:
    """Return the table with the version, the exit code and the counts of each tester."""
    rows: list[str] = []
    for run in runs:
        tool = TOOLS[run.tool]
        counts = "".join(f"<td>{run.counts.get(result, 0)}</td>" for result in RESULTS)
        rows.append(
            f"<tr><td>{link(tool.url, tool.name)}</td><td><code>{html.escape(run.version)}</code></td>"
            f"<td>{run.exit_code}</td><td>{run.total}</td>{counts}</tr>"
        )

    return ["<h2>Runs</h2>" + table_head("Tool", "Version", "Exit code", "Checks", *RESULTS), *rows, "</tbody></table>"]


def render_run_notes(runs: Iterable[ToolRun]) -> list[str]:
    """Return the note of each tester and a banner for each one that ended without a result."""
    parts: list[str] = []
    for run in runs:
        name = html.escape(TOOLS[run.tool].name)
        if run.note:
            parts.append(f'<p class="note">{name}: {html.escape(run.note)}.</p>')

        if not run.total:
            parts.append(
                f'<p class="banner">{name} aborted before its first result (exit code {run.exit_code}). This run is '
                "not a passing result.</p>"
            )

    return parts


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


def render_expected(expected: Iterable[Entry], tools: Collection[str]) -> list[str]:
    """Return the table of the expected non-passing results of the given tools, with reasons and sources."""
    rows = [render_expected_row(entry) for entry in expected if entry["tester"] in tools]

    return [
        "<h2>Expected non-passing results</h2>",
        '<p class="note">Listed in eng/external-testers/report/known-deviations.json: the tester expects behavior the '
        "RFC does not require, sends values the RFC forbids, has a defect, or needs an optional feature this "
        f"profile does not use. {len(rows)} rows.</p>",
        table_head("Tool", "Check", "Result", "Category", "Reason", "RFC text", "Sources"),
        *rows,
        "</tbody></table>",
    ]


def render_expected_row(entry: Entry) -> str:
    """Return the table row of one known deviation."""
    quotes = "".join(
        f"<p>{link(quote['url'], f'{quote["document"]} section {quote["section"]}, lines {quote["lines"]}')}: "
        f'"{html.escape(quote["quote"])}"</p>'
        for quote in entry["rfc"]
    )

    sources = [
        f"{link(source['url'], source['title'])} (retrieved {html.escape(source['retrieved'])})"
        for source in entry["sources"]
    ]

    cells = "<br>".join(sources)
    if entry["adr"]:
        cells += f"<br>Decision record {html.escape(entry['adr'])}"

    if entry["issue"]:
        cells += f"<br>{link(entry['issue'], 'upstream issue')}"

    return (
        f"<tr><td>{html.escape(entry['tester'])}</td><td>{html.escape(entry['check'])}</td>"
        f'<td class="{entry["result"]}">{entry["result"]} (expected)</td>'
        f"<td>{html.escape(entry['category'])}</td><td>{html.escape(entry['reason'])}"
        f"<p>Measured: {html.escape(entry['measurement'])}</p></td>"
        f"<td>{quotes}</td><td>{cells}</td></tr>"
    )


def render_checks(checks: Iterable[Check], expected: Iterable[Entry], tools: Iterable[str]) -> list[str]:
    """Return the filters and the table with every check of the testers."""
    listed = {(entry["tester"], entry["check"], entry["result"]) for entry in expected}
    rows = [render_check(check, (check.tool, check.ident, check.result) in listed) for check in checks]
    tool_options = "".join(f'<option value="{tool}">{html.escape(TOOLS[tool].name)}</option>' for tool in tools)
    result_options = "".join(f'<option value="{result}">{result}</option>' for result in RESULTS)

    return [
        '<h2>Checks</h2><div class="filters">'
        f'<label>Tool <select id="tool"><option value="">all</option>{tool_options}</select></label>'
        f'<label>Result <select id="result"><option value="">all</option>{result_options}</select></label>'
        '<label>Text <input id="text" type="search"></label><span id="shown" class="note"></span></div>'
        + table_head("Tool", "Check", "Result", "RFC reference", "Message", attributes=' id="checks"'),
        *rows,
        "</tbody></table>",
    ]


def render_check(check: Check, expected: bool) -> str:
    """Return the table row of one check."""
    label = f"{check.result} (expected)" if expected else check.result

    return (
        f'<tr data-tool="{check.tool}" data-result="{check.result}"><td>{check.tool}</td>'
        f'<td>{html.escape(check.name)}</td><td class="{check.result}">{label}</td>'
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
