"""Run the SCIM 2.0 specification test that Okta publishes against the reference host.

Usage: python okta_spec_test.py <test file> <results file>

Okta publishes the test as an export for the BlazeMeter Runscope service. This script sends the same requests in
the same order and evaluates the same assertions. It writes one JSON line per request with the assertions that
failed, and exits 1 when a request failed. An assertion or step this script does not know stops it with exit 2,
so a changed test file never passes unread.

The initial variables follow the names and the form Okta documents. Okta asks for at least one existing user, so
the script creates one first. The five-second pauses between the requests are left out, because no request depends
on elapsed time. The JavaScript of the Groups request is not run: it logs whether groups exist and has no
condition that fails on a list response.
https://developer.okta.com/docs/guides/scim-provisioning-integration-prepare/main/

Why Python: the file is JSON over HTTP, which needs only the standard library of the pinned helper image.
"""

import json
import os
import re
import secrets
import ssl
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
from pathlib import Path

USER = "urn:ietf:params:scim:schemas:core:2.0:User"
VARIABLE = re.compile(r"\{\{(\w+)\}\}")
PATH_PART = re.compile(r"([^.\[\]]+)|\[(\d+)\]")
MISSING = object()


class Unsupported(Exception):
    """The test file uses a form this script does not know."""


def initial_variables(base_url, token):
    """Return the variables Okta's initial script sets, with a random part per run."""
    number = str(secrets.randbelow(900) + 100)
    family = "H" + "".join(secrets.choice("abcdefghijklmnopqrstuvwxyz") for _ in range(7)) + number
    given = "Runscope" + number
    address = f"{given}{family}@example.com"

    return {
        "SCIMBaseURL": base_url,
        "auth": "Bearer " + token,
        "InvalidUserEmail": "abcdefgh@example.com",
        "UserIdThatDoesNotExist": "010101001010101011001010101011",
        "randomEmail": address,
        "randomUsername": address,
        "randomUsernameCaps": f"{given}{family}".upper() + "@example.com",
        "randomGivenName": given,
        "randomFamilyName": family,
    }


def expand(text, variables):
    """Replace every {{name}}; a name without a value stops the run."""
    def value(match):
        if match.group(1) not in variables:
            raise Unsupported(f"the variable {match.group(1)} has no value")

        return variables[match.group(1)]

    return VARIABLE.sub(value, text)


def send(method, url, headers, body=None):
    """Send one request and return its status, its JSON body or None, and the elapsed milliseconds."""
    # WHY: The file holds filters with raw spaces and quotes; its service encodes them before sending.
    target = urllib.parse.quote(url, safe=":/?&=%@")
    request = urllib.request.Request(target, data=body.encode() if body else None, headers=headers, method=method)
    started = time.monotonic()
    try:
        response = urllib.request.urlopen(request, timeout=30, context=ssl.create_default_context())
    except urllib.error.HTTPError as error:
        response = error

    with response:
        data = response.read()
        status = response.status

    elapsed = (time.monotonic() - started) * 1000
    try:
        return status, json.loads(data) if data else None, elapsed
    except ValueError:
        return status, None, elapsed


def read_path(document, path):
    """Return the value at a path such as Resources[0].name.familyName, or MISSING."""
    value = document
    for name, index in PATH_PART.findall(path):
        if name:
            value = value.get(name, MISSING) if isinstance(value, dict) else MISSING
        else:
            value = value[int(index)] if isinstance(value, list) and int(index) < len(value) else MISSING

        if value is MISSING:
            return MISSING

    return value


def text_of(value):
    """Return a JSON value as the text the test file compares it with, so true equals "true"."""
    return value if isinstance(value, str) else json.dumps(value)


def is_number(value):
    """Return whether a JSON value is a number; true and false are not."""
    return isinstance(value, (int, float)) and not isinstance(value, bool)


def holds(comparison, actual, expected):
    """Evaluate one comparison of the test file."""
    if comparison == "not_empty":
        return actual is not MISSING and actual not in (None, "", [], {})

    if comparison == "is_a_number":
        return is_number(actual)

    if comparison == "equal_number":
        return is_number(actual) and actual == float(expected)

    if comparison == "is_less_than":
        return is_number(actual) and actual < float(expected)

    if comparison == "equal":
        return actual is not MISSING and text_of(actual) == expected

    if comparison == "has_value":
        return isinstance(actual, list) and expected in [text_of(item) for item in actual]

    if comparison == "contains":
        return actual is not MISSING and expected in text_of(actual)

    raise Unsupported(f"the comparison {comparison} is unknown")


def run_step(step, variables):
    """Send the request of one step and return its result line; store the variables it extracts."""
    headers = {name: expand(", ".join(values), variables) for name, values in step["headers"].items()}
    body = expand(step["body"], variables) if step.get("body") else None
    status, document, elapsed = send(step["method"], expand(step["url"], variables), headers, body)
    sources = {"response_status": status, "response_time": elapsed}
    failed = []
    for assertion in step["assertions"]:
        source, path = assertion["source"], assertion.get("property") or ""
        if source != "response_json" and source not in sources:
            raise Unsupported(f"the assertion source {source} is unknown")

        actual = read_path(document, path) if source == "response_json" else sources[source]
        expected = expand(assertion["value"] or "", variables)
        if not holds(assertion["comparison"], actual, expected):
            # WHY: The template instead of the value, so no generated address reaches a report.
            wanted = f"{path or source} {assertion['comparison']} {assertion['value'] or ''}"
            failed.append(wanted.strip())

    for variable in step.get("variables") or []:
        value = read_path(document, variable["property"])
        if value is not MISSING:
            variables[variable["name"]] = text_of(value)

    return {"check": " ".join(step["note"].split()), "result": "FAIL" if failed else "PASS",
            "assertions": len(step["assertions"]), "status": status, "failed": failed}


def create_first_user(variables):
    """Create the user Okta requires before the test starts."""
    user = {"schemas": [USER], "userName": "existing-user", "active": True,
            "name": {"givenName": "Existing", "familyName": "User"},
            "emails": [{"value": "existing-user@example.com", "type": "work", "primary": True}]}
    status, _, _ = send("POST", variables["SCIMBaseURL"] + "/Users", {
        "Authorization": variables["auth"], "Content-Type": "application/scim+json"}, json.dumps(user))
    if status not in (201, 409):
        raise Unsupported(f"the user the test needs was not created (HTTP {status})")


def main():
    """Run every request of the test file and write the results."""
    steps = json.loads(Path(sys.argv[1]).read_text(encoding="utf-8"))["steps"]
    variables = initial_variables(os.environ["SCIM_BASE_URL"], os.environ["SCIM_AUTH_TOKEN"])
    results = []
    try:
        create_first_user(variables)
        for step in steps:
            if step["step_type"] == "pause":
                continue

            if step["step_type"] != "request" or step.get("skipped"):
                raise Unsupported(f"the step type {step['step_type']} is unknown or skipped")

            results.append(run_step(step, variables))
    except Unsupported as error:
        print("okta-spec-test:", error, file=sys.stderr)
        sys.exit(2)

    Path(sys.argv[2]).write_text("".join(json.dumps(result) + "\n" for result in results), encoding="utf-8")
    sys.exit(any(result["result"] != "PASS" for result in results))


if __name__ == "__main__":
    main()
