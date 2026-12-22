"""Turn the raw results of one conformance run into the two public HTML reports and a text summary.

Usage: python report.py <results directory of one profile>

Inputs are the directories that run-tester.sh writes, one per tester, the results of check_profile.py and the
gate settings of the run. Outputs under html/ are scim-compliance.html, the interactive report that
scim2/test-suite generates from its own results, and scim-conformance-checks.html, a self-contained table of
the profile checks and of every scim-validator, scim2-tester and Okta spec test check with its result and RFC
reference. summary.json lists the counts, every non-passing check and every skipped or untested check with its
reason; summary.txt, which the job prints, holds the counts and names only the deviations that
known-deviations.json does not list.

known-deviations.json next to this script lists the non-passing results that are expected, each with its reason,
RFC lines and sources. Both HTML reports show those rows separately as expected; the summary flags every
non-passing row that the file does not list and every listed row whose check passed or did not run. These flags
are report-only for now and do not change the exit code.

The run fails (exit 1) when a tester left no status, a status belongs to another run, an expected result file is
missing, a tester produced no result, a profile check failed or is missing, or a report would publish a token or
key. Failing tester checks do not fail the run: the reports are diagnostic. A tester without results is shown as
aborted, never as an empty passing table.

Why Python: the results come from Java, Python and Go tools; reading XML, JSON and source catalogs needs only the
standard library, and the script runs in the same pinned image as the other helpers.
"""

import ast
import datetime
import html
import json
import os
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

TOOLS = {
    "scim-validator": ("scimsandbox/scim-validator", "https://github.com/scimsandbox/scim-validator"),
    "scim2-tester": ("scim2-tester via scim2-cli", "https://github.com/python-scim/scim2-tester"),
    "scim2-test-suite": ("scim2/test-suite", "https://github.com/scim2/test-suite"),
    "okta-spec-test": ("Okta SCIM 2.0 spec test",
                       "https://developer.okta.com/docs/guides/scim-provisioning-integration-prepare/main/"),
}

# WHY: scim2/test-suite brings its own HTML report; the check table shows every other tool.
TABLE_TOOLS = ("scim-validator", "scim2-tester", "okta-spec-test")

MAX_REPORT_BYTES = 4 * 1024 * 1024
RFC_SECTION = re.compile(r"RFC\s*(\d{4})\s+Section\s+([0-9.]+)")
SPEC_REF = re.compile(r'@SpecRef\("([^"]+)"\)')
REQUIREMENT_ID = re.compile(r"^(RFC\d{4}-[0-9.]+-(?:imp-)?[0-9a-f]+)[: ]")
FEATURE = re.compile(r'^\s*def\s+"((?:[^"\\]|\\.)*)"\s*\(')
# WHY: The run's tokens are checked by value; RFC 7644 examples in the suite report quote placeholder bearer
# headers, so the header text alone is not a leak.
SECRET_MARKERS = ["PRIVATE KEY-----", "BEGIN CERTIFICATE"]
KNOWN_DEVIATIONS = Path(__file__).with_name("known-deviations.json")


class RunError(Exception):
    """The results of the run are incomplete or unsafe to publish."""


def read_status(root, tool, nonce):
    """Return the status a tester wrote; it must exist and belong to this run."""
    path = root / tool / "status.json"
    if not path.is_file():
        raise RunError(f"{tool} left no status.json; the tester did not finish")

    status = json.loads(path.read_text())
    if status.get("nonce") != nonce:
        raise RunError(f"{tool} status.json belongs to another run")

    return status


def read_profile_checks(root, nonce):
    """Return the results of check_profile.py; they must exist and belong to this run."""
    path = root / "profile-check" / "profile-check.json"
    if not path.is_file():
        raise RunError("check-profile left no profile-check.json; the profile was not checked")

    checks = json.loads(path.read_text())
    if checks.get("nonce") != nonce:
        raise RunError("profile-check.json belongs to another run")

    return checks


def rfc_link(rfc, section):
    """Return the RFC Editor address of a section."""
    return f"https://www.rfc-editor.org/rfc/rfc{rfc}#section-{section}"


def validator_catalog(root):
    """Map each Spock feature name to its requirement IDs and each ID to its RFC and section."""
    catalog = root / "scim-validator" / "catalog"
    features = {}
    for source in sorted(catalog.glob("*.groovy")):
        pending = []
        for line in source.read_text(encoding="utf-8").splitlines():
            pending += SPEC_REF.findall(line)
            match = FEATURE.match(line)
            if match:
                name = match.group(1).replace('\\"', '"')
                features.setdefault(name, []).extend(pending)
                pending = []

    sections = {}
    table = catalog / "TEST_SPEC_MAP.md"
    for line in table.read_text(encoding="utf-8").splitlines() if table.is_file() else []:
        cells = [cell.strip() for cell in line.strip().strip("|").split("|")]
        if len(cells) >= 6 and cells[0].startswith("RFC"):
            section = re.sub(r"^\[([^\]]+)\].*$", r"\1", cells[5])
            sections[cells[0]] = (cells[4], section)

    return features, sections


def feature_refs(name, features, sections):
    """Return the RFC references of a test case.

    Unrolled cases carry a suffix after the feature name, and every feature name starts with its requirement ID,
    which serves when the source lookup finds no @SpecRef.
    """
    ids = features.get(name)
    if ids is None:
        candidates = [key for key in features if name.startswith(key)]
        ids = features[max(candidates, key=len)] if candidates else []

    if not ids and (match := REQUIREMENT_ID.match(name)):
        ids = [match.group(1)]

    refs = []
    for ident in dict.fromkeys(ids):
        rfc, section = sections.get(ident, ("", ""))
        refs.append({"id": ident, "rfc": rfc, "section": section})

    return refs


def short(text, limit=200):
    """Return text on one line, shortened for a table cell."""
    line = " ".join((text or "").split())

    return line if len(line) <= limit else line[: limit - 3] + "..."


def validator_message(result, text):
    """Return the failed condition and the HTTP status of a validator result, without response content.

    Spock prints a bare "Condition not satisfied:" first, the condition on the next line and the evaluated values
    below it. The values and the captured response carry generated data and bodies, so the cell keeps only the
    condition, the validator's own explanation, and the status and scimType decoded from the captured response.
    """
    if result == "SKIP":
        return short((text or "").splitlines()[0] if text else "")

    lines = [line.strip() for line in (text or "").splitlines() if line.strip()]
    parts = lines[:2] if lines and lines[0].startswith("Condition") else lines[:1]
    # WHY: The validator's explanations quote response bodies after a brace and generated addresses.
    explanation = [re.sub(r"[^\s'\"]+@[^\s'\"]+", "<address>", line.split("{", 1)[0]).rstrip(" :")
                   for line in lines if re.match(r"RFC \d{4} [0-9.]+:", line)]
    decoded = " ".join(bytes(int(value) for value in match.split(",") if value.strip()).decode("utf-8", "replace")
                       for match in re.findall(r"content=\[([0-9, ]+)\]", text or ""))
    status = re.findall(r'"status":\s*"?(\d{3})', decoded) or re.findall(r"status:(\d{3})", text or "")
    scim_type = re.findall(r'"scimType":\s*"(\w+)"', decoded) or re.findall(r"scimType:(\w+)", text or "")
    response = ", ".join(filter(None, [status and "HTTP " + status[0], scim_type and "scimType " + scim_type[0]]))

    return short(" ".join(parts + explanation[:1]) + (f" [{response}]" if response else ""), 300)


def validator_checks(root):
    """Read the Surefire XML of scim-validator into checks."""
    features, sections = validator_catalog(root)
    checks = []
    for path in sorted((root / "scim-validator" / "junit").glob("TEST-*.xml")):
        for case in ET.parse(path).getroot().iter("testcase"):
            name = case.get("name", "")
            spec = case.get("classname", "")
            result, message = "PASS", ""
            for tag, label in (("failure", "FAIL"), ("error", "ERROR"), ("skipped", "SKIP")):
                node = case.find(tag)
                if node is not None:
                    result = label
                    message = node.get("message") or node.text or ""
                    break

            checks.append({
                "tool": "scim-validator",
                "check": f"{spec}: {name}" if spec else name,
                "result": result,
                "message": validator_message(result, message),
                "refs": feature_refs(name, features, sections),
            })

    return checks


def tester_catalog(root):
    """Map each scim2-tester checker function to the RFC sections its documentation quotes."""
    refs = {}
    for source in sorted((root / "scim2-tester" / "catalog").glob("*.py")):
        for node in ast.walk(ast.parse(source.read_text(encoding="utf-8"))):
            if isinstance(node, ast.FunctionDef):
                doc = ast.get_docstring(node) or ""
                found = [{"id": "", "rfc": rfc, "section": section.rstrip(".")}
                         for rfc, section in RFC_SECTION.findall(doc)]
                refs[node.name] = list({(r["rfc"], r["section"]): r for r in found}.values())

    return refs


TESTER_RESULTS = {"PASSED": "PASS", "FAILED": "FAIL", "WARNING": "WARN", "SKIPPED": "SKIP"}


def tester_checks(root):
    """Read the JSONL results of scim2-tester into checks."""
    refs = tester_catalog(root)
    checks = []
    path = root / "scim2-tester" / "results.jsonl"
    for line in path.read_text(encoding="utf-8").splitlines() if path.is_file() else []:
        if not line.strip():
            continue

        item = json.loads(line)
        checks.append({
            "tool": "scim2-tester",
            "check": item["id"],
            "result": TESTER_RESULTS.get(item["outcome"], item["outcome"]),
            "message": short(f"{item['status']}: {item.get('reason') or ''}".rstrip(": "), 300),
            "refs": refs.get(item["title"], []),
        })

    return checks


def okta_checks(root):
    """Read the JSONL results of okta_spec_test.py into checks; the test names no RFC sections."""
    path = root / "okta-spec-test" / "results.jsonl"
    checks = []
    for line in path.read_text(encoding="utf-8").splitlines() if path.is_file() else []:
        item = json.loads(line)
        checks.append({
            "tool": "okta-spec-test",
            "check": item["check"],
            "result": item["result"],
            "message": short(f"HTTP {item['status']}: " + "; ".join(item["failed"]) if item["failed"] else "", 300),
            "refs": [],
        })

    return checks


def suite_results(root):
    """Read the JSON report of scim2/test-suite; it must exist for the interactive report."""
    path = root / "scim2-test-suite" / "compliance-report.json"
    if not path.is_file() or not path.stat().st_size:
        return None

    return json.loads(path.read_text(encoding="utf-8"))


def check_id(tool, check):
    """Return the stable ID of a check: the requirement ID for scim-validator, the tool's own ID otherwise."""
    if tool == "scim-validator":
        name = check.split(": ", 1)[-1]
        if match := REQUIREMENT_ID.match(name):
            return match.group(1)

    return check


def read_known_deviations(path):
    """Return the entries of the known deviations file, keyed by tool, check ID and profile."""
    if not path.is_file():
        raise RunError(f"{path.name} is missing; it lists the expected non-passing results")

    entries = {}
    for entry in json.loads(path.read_text(encoding="utf-8"))["entries"]:
        for profile in entry["profiles"]:
            key = (entry["tester"], entry["check"], profile)
            if key in entries:
                raise RunError(f"{path.name} lists {key} twice")

            entries[key] = entry

    return entries


def match_deviations(rows, entries, profile):
    """Split the results of one profile against the known deviations.

    rows holds (tool, check ID, result) for every result of the run, passing ones included. A non-passing row is
    expected when an entry for this profile names the same check and result; otherwise it is unlisted. An entry of
    this profile is stale when its check passed, returned another result, or did not run.
    """
    expected, unlisted, seen = [], [], {}
    for tool, ident, result in rows:
        seen.setdefault((tool, ident), set()).add(result)
        if result == "PASS":
            continue

        entry = entries.get((tool, ident, profile))
        if entry and entry["result"] == result:
            expected.append(entry)
        else:
            unlisted.append({"tool": tool, "check": ident, "result": result,
                             "listed": entry["result"] if entry else None})

    stale = []
    for (tool, ident, owner), entry in entries.items():
        results = seen.get((tool, ident), set())
        if owner == profile and entry["result"] not in results:
            stale.append({"tool": tool, "check": ident, "listed": entry["result"],
                          "observed": ", ".join(sorted(results)) or "not run"})

    return expected, unlisted, stale


def count(checks):
    """Count the checks per result."""
    counts = {}
    for check in checks:
        counts[check["result"]] = counts.get(check["result"], 0) + 1

    return counts


def redact(checks, secrets):
    """Remove run secrets from every message before it reaches a report."""
    for check in checks:
        for secret in secrets:
            check["message"] = check["message"].replace(secret, "[redacted]")


def render_refs(refs):
    """Return the RFC reference cell of a check."""
    links = []
    for ref in refs:
        if ref["rfc"] and ref["section"]:
            label = f"RFC {ref['rfc']} {ref['section']}"
            title = f' title="{html.escape(ref["id"])}"' if ref["id"] else ""
            links.append(f'<a href="{rfc_link(ref["rfc"], ref["section"])}"{title}>{html.escape(label)}</a>')
        elif ref["id"]:
            links.append(html.escape(ref["id"]))

    return "<br>".join(links) or '<span class="none">none given by the tool</span>'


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


def render_expected(expected, tools):
    """Return the table of the expected non-passing results of the given tools, with reasons and sources."""
    rows = [entry for entry in expected if entry["tester"] in tools]
    out = ["<h2>Expected non-passing results</h2>",
           '<p class="note">Listed in docker/conformance/known-deviations.json: the tester expects behavior the RFC '
           "does not require, sends values the RFC forbids, has a defect, or needs an optional feature this "
           f"profile does not use. {len(rows)} rows.</p>",
           "<table><thead><tr><th>Tool</th><th>Check</th><th>Result</th><th>Category</th><th>Reason</th>"
           "<th>RFC text</th><th>Sources</th></tr></thead><tbody>"]
    for entry in rows:
        quotes = "".join(
            f'<p><a href="{html.escape(ref["url"])}">{html.escape(ref["document"])} section '
            f'{html.escape(ref["section"])}, lines {html.escape(ref["lines"])}</a>: '
            f'"{html.escape(ref["quote"])}"</p>' for ref in entry["rfc"])
        sources = "<br>".join(
            f'<a href="{html.escape(source["url"])}">{html.escape(source["title"])}</a> '
            f'(retrieved {html.escape(source["retrieved"])})' for source in entry["sources"])
        decision = f'<br>Decision record {html.escape(entry["adr"])}' if entry["adr"] else ""
        issue = (f'<br><a href="{html.escape(entry["issue"])}">upstream issue</a>' if entry["issue"] else "")
        out.append(f'<tr><td>{html.escape(entry["tester"])}</td><td>{html.escape(entry["check"])}</td>'
                   f'<td class="{entry["result"]}">{entry["result"]} (expected)</td>'
                   f'<td>{html.escape(entry["category"])}</td><td>{html.escape(entry["reason"])}</td>'
                   f"<td>{quotes}</td><td>{sources}{decision}{issue}</td></tr>")

    out.append("</tbody></table>")

    return out


def render_unexpected(unlisted, stale, tools):
    """Return banners for non-passing rows missing from the known deviations and for stale entries."""
    out = []
    missing = [row for row in unlisted if row["tool"] in tools]
    if missing:
        out.append(f'<p class="banner">{len(missing)} non-passing results are not listed as expected: '
                   + "; ".join(html.escape(f'{row["tool"]} {row["check"]} {row["result"]}') for row in missing)
                   + "</p>")

    old = [row for row in stale if row["tool"] in tools]
    if old:
        out.append(f'<p class="banner">{len(old)} expected entries no longer match the run: '
                   + "; ".join(html.escape(f'{row["tool"]} {row["check"]} listed {row["listed"]}, observed '
                                           f'{row["observed"]}') for row in old) + "</p>")

    return out


SUITE_STYLE = ("font-family:system-ui,sans-serif;font-size:.875rem;margin:1.5rem;padding:1rem;"
               "border:1px solid #d0d7de;background:#fff;color:#1b1f24")


def annotate_suite_report(page, expected, unlisted, stale):
    """Insert the expected, unlisted and stale rows of scim2/test-suite into its own interactive report."""
    tools = ("scim2-test-suite",)
    block = "\n".join([f'<section id="known-deviations" style="{SUITE_STYLE}">',
                        f"<style>#known-deviations table{{border-collapse:collapse;width:100%}}"
                        f"#known-deviations td,#known-deviations th{{border:1px solid #d0d7de;padding:.3rem .5rem;"
                        f"text-align:left;vertical-align:top}}#known-deviations .banner{{color:#cf222e;"
                        f"font-weight:600}}</style>",
                        *render_unexpected(unlisted, stale, tools), *render_expected(expected, tools),
                        "</section>"])
    marker = "</body>"
    if marker not in page:
        raise RunError("the scim2/test-suite report has no </body>; the expected rows cannot be added")

    head, tail = page.rsplit(marker, 1)

    return head + block + marker + tail


def render_profile(profile_checks):
    """Return the section of the profile checks, which state what this profile of the host must show."""
    out = ["<h2>Profile checks</h2>",
           '<p class="note">Checks of this run itself, made before the testers start: what the profile of the '
           "reference host advertises and how it answers an asynchronous request.</p>",
           "<table><thead><tr><th>Check</th><th>Result</th><th>Observed</th></tr></thead><tbody>"]
    for check in profile_checks["checks"]:
        out.append(f'<tr><td>{html.escape(check["check"])}</td><td class="{check["result"]}">{check["result"]}</td>'
                   f'<td>{html.escape(short(check["observed"], 300))}</td></tr>')

    out.append("</tbody></table>")

    return out


def render(runs, checks, meta, profile_checks, deviations):
    """Return the self-contained HTML of the check table."""
    expected, unlisted, stale = deviations
    tools = TABLE_TOOLS
    out = ["<!DOCTYPE html>", '<html lang="en"><head><meta charset="utf-8">',
           '<meta name="viewport" content="width=device-width, initial-scale=1">',
           "<title>SCIM conformance checks</title>", f"<style>{STYLE}</style></head><body>",
           "<h1>SCIM conformance checks</h1>",
           (f'<p>Doka.Scim {html.escape(meta["version"])} at commit <code>{html.escape(meta["commit"])}</code>, '
            f'reference host profile <strong>{html.escape(meta["profile"])}</strong>, generated '
            f'{html.escape(meta["generated"])}.</p>'),
           *render_profile(profile_checks),
           ('<p class="note">External black-box checks of the reference host with MariaDB. The results are '
            "diagnostic and do not gate a release. SKIP means the tool did not evaluate the check, for example "
            "because a capability was not discovered; it is not a decision that the requirement does not apply. "
            "Each tool counts in its own units, so the counts of the tools cannot be added up.</p>"),
           ("<h2>Runs</h2><table><thead><tr><th>Tool</th><th>Version</th><th>Exit code</th><th>Checks</th>"
            "<th>PASS</th><th>FAIL</th><th>ERROR</th><th>WARN</th><th>SKIP</th></tr></thead><tbody>")]
    for tool, run in runs.items():
        counts = run["counts"]
        name, url = TOOLS[tool]
        out.append(
            f'<tr><td><a href="{url}">{html.escape(name)}</a></td><td><code>{html.escape(run["version"])}</code>'
            f'</td><td>{run["exitCode"]}</td><td>{run["total"]}</td>'
            + "".join(f"<td>{counts.get(key, 0)}</td>" for key in ("PASS", "FAIL", "ERROR", "WARN", "SKIP"))
            + "</tr>")

    out.append("</tbody></table>")
    out += render_unexpected(unlisted, stale, tools)
    for tool, run in runs.items():
        if run["note"]:
            out.append(f'<p class="note">{html.escape(TOOLS[tool][0])}: {html.escape(run["note"])}.</p>')

        if not run["total"]:
            out.append(f'<p class="banner">{html.escape(TOOLS[tool][0])} aborted before its first result '
                       f'(exit code {run["exitCode"]}). This run is not a passing result.</p>')

    out += render_expected(expected, tools)
    out.append('<h2>Checks</h2><div class="filters">'
               '<label>Tool <select id="tool"><option value="">all</option>'
               + "".join(f'<option value="{tool}">{html.escape(TOOLS[tool][0])}</option>' for tool in runs)
               + '</select></label><label>Result <select id="result"><option value="">all</option>'
               + "".join(f'<option value="{key}">{key}</option>' for key in ("PASS", "FAIL", "ERROR", "WARN", "SKIP"))
               + '</select></label><label>Text <input id="text" type="search"></label>'
               '<span id="shown" class="note"></span></div>'
               '<table id="checks"><thead><tr><th>Tool</th><th>Check</th><th>Result</th><th>RFC reference</th>'
               "<th>Message</th></tr></thead><tbody>")
    for check in checks:
        label = check["result"] + (" (expected)" if check.get("expected") else "")
        out.append(
            f'<tr data-tool="{check["tool"]}" data-result="{check["result"]}"><td>{check["tool"]}</td>'
            f'<td>{html.escape(check["check"])}</td><td class="{check["result"]}">{label}</td>'
            f'<td>{render_refs(check["refs"])}</td><td>{html.escape(check["message"])}</td></tr>')

    out.append(f"</tbody></table><script>{SCRIPT}</script></body></html>")

    return "\n".join(out)


def check_public(path, secrets):
    """Fail when a report is too large, not UTF-8, loads remote content or contains run secrets."""
    data = path.read_bytes()
    if not data or len(data) > MAX_REPORT_BYTES:
        raise RunError(f"{path.name} is empty or larger than 4 MiB")

    text = data.decode("utf-8")
    if re.search(r'<(?:script|link|img|iframe)[^>]+(?:src|href)\s*=\s*["\']?https?:', text, re.IGNORECASE):
        raise RunError(f"{path.name} loads remote content")

    for secret in [*secrets, *SECRET_MARKERS]:
        if secret in text:
            raise RunError(f"{path.name} contains run material that must not be published")


def main():
    """Build the reports and the summary; exit 1 when the run is not usable."""
    root = Path(sys.argv[1])
    settings = json.loads(Path("/gate/settings.json").read_text())
    secrets = list(settings["tokens"].values()) + settings.get("secrets", [])
    meta = {
        "commit": os.environ.get("DOKA_SCIM_COMMIT") or "unknown",
        "version": os.environ.get("DOKA_SCIM_VERSION") or "working tree",
        "profile": root.name,
        "generated": datetime.datetime.now(datetime.UTC).strftime("%Y-%m-%d %H:%M UTC"),
    }

    try:
        statuses = {tool: read_status(root, tool, settings["nonce"]) for tool in TOOLS}
        known = read_known_deviations(KNOWN_DEVIATIONS)
        profile_checks = read_profile_checks(root, settings["nonce"])
        # WHY: Compose mounts every profile at /results, so the directory name does not tell the profile.
        meta["profile"] = profile_checks.get("profile") or meta["profile"]
        checks = validator_checks(root) + tester_checks(root) + okta_checks(root)
        redact(checks, secrets)
        suite = suite_results(root)
        suite_html = root / "scim2-test-suite" / "scim-compliance.html"
        if suite is None or not suite_html.is_file():
            raise RunError("scim2/test-suite wrote no JSON report or no HTML report; see its go-test.log")

        runs = {}
        for tool in TABLE_TOOLS:
            own = [check for check in checks if check["tool"] == tool]
            runs[tool] = {"version": statuses[tool]["version"], "exitCode": statuses[tool]["exitCode"],
                          "total": len(own), "counts": count(own), "note": statuses[tool].get("note") or ""}

        rows = [(check["tool"], check_id(check["tool"], check["check"]), check["result"]) for check in checks]
        for key, result in (("passed", "PASS"), ("failures", "FAIL"), ("warnings", "WARN")):
            rows += [("scim2-test-suite", entry.get("id"), result) for entry in suite.get(key) or []]

        deviations = match_deviations(rows, known, meta["profile"])
        listed = {(entry["tester"], entry["check"]) for entry in deviations[0]}
        for check in checks:
            check["expected"] = (check["tool"], check_id(check["tool"], check["check"])) in listed

        out = root / "html"
        out.mkdir(exist_ok=True)
        for old in out.iterdir():
            old.unlink()

        (out / "scim-conformance-checks.html").write_text(
            render(runs, checks, meta, profile_checks, deviations), encoding="utf-8")
        (out / "scim-compliance.html").write_text(
            annotate_suite_report(suite_html.read_text(encoding="utf-8"), *deviations), encoding="utf-8")
        for path in out.iterdir():
            check_public(path, secrets)
    except RunError as error:
        print("report:", error, file=sys.stderr)
        sys.exit(1)

    suite_counts = {key: len(suite.get(key) or []) for key in ("failures", "warnings", "passed", "untested")}
    summary = {
        "meta": meta,
        "runs": runs,
        "suite": {"version": statuses["scim2-test-suite"]["version"],
                  "exitCode": statuses["scim2-test-suite"]["exitCode"], "requirements": suite_counts,
                  "coverage": suite.get("coverage"),
                  "failures": [entry.get("id") for entry in suite.get("failures") or []]},
        "profileChecks": profile_checks["checks"],
        "notPassing": [{key: check[key] for key in ("tool", "check", "result", "message")}
                       for check in checks if check["result"] not in ("PASS", "SKIP")],
        "skipped": [{key: check[key] for key in ("tool", "check", "message")}
                    for check in checks if check["result"] == "SKIP"],
        "untested": [entry.get("id") for entry in suite.get("untested") or []],
        "knownDeviations": {
            "expected": [{key: entry[key] for key in ("tester", "check", "result", "category")}
                         for entry in deviations[0]],
            "unlisted": deviations[1],
            "stale": deviations[2],
        },
    }

    (root / "summary.json").write_text(json.dumps(summary, indent=2))
    failed_profile = [check for check in profile_checks["checks"] if check["result"] != "PASS"]
    lines = [f"profile {meta['profile']}: {len(profile_checks['checks'])} checks, {len(failed_profile)} failed"]
    lines += [f"  FAIL profile {check['check']}: {check['observed']}" for check in failed_profile]
    expected, unlisted, stale = deviations
    suite_total = sum(suite_counts[key] for key in ("failures", "warnings", "passed"))
    passed = {tool: (run["counts"].get("PASS", 0), run["total"]) for tool, run in runs.items()}
    passed["scim2-test-suite"] = (suite_counts["passed"], suite_total)
    for tool, (good, total) in passed.items():
        known_rows = sum(entry["tester"] == tool for entry in expected)
        new_rows = sum(row["tool"] == tool for row in unlisted)
        lines.append(f"{tool}: {good} of {total} passed, {known_rows} known deviations, {new_rows} new")

    lines += [f"scim2-test-suite: {suite_counts['untested']} untested"] if suite_counts["untested"] else []
    lines.append(f"known deviations: {len(expected)} non-passing rows listed as expected, {len(unlisted)} not "
                 f"listed, {len(stale)} stale entries")
    lines += [f"  UNLISTED {row['tool']} {row['check']} {row['result']}"
              + (f" (listed as {row['listed']})" if row["listed"] else "") for row in unlisted]
    lines += [f"  STALE {row['tool']} {row['check']} listed {row['listed']}, observed {row['observed']}"
              for row in stale]
    aborted = [tool for tool, run in runs.items() if not run["total"]] + (["scim2-test-suite"] if not suite_total else [])
    lines += [f"ABORTED {tool}: no result; the run is not usable" for tool in aborted]
    lines += ["PROFILE NOT IN PLACE: a profile check failed; the run is not usable"] if failed_profile else []
    (root / "summary.txt").write_text("\n".join(lines) + "\n")
    print("\n".join(lines))

    # WHY: The reports show an aborted tester or a failed profile check, but such a run must not pass.
    if aborted or failed_profile:
        sys.exit(1)


if __name__ == "__main__":
    main()
