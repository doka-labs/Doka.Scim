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

import argparse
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
from collections.abc import Callable
from dataclasses import dataclass
from pathlib import Path
from typing import Any, NotRequired, TypedDict, cast

USER = "urn:ietf:params:scim:schemas:core:2.0:User"
VARIABLE = re.compile(r"\{\{(\w+)\}\}")
PATH_PART = re.compile(r"([^.\[\]]+)|\[(\d+)\]")


class Assertion(TypedDict):
    """An assertion of the test file; property is the path in the response body."""

    source: str
    comparison: str
    property: NotRequired[str | None]
    value: NotRequired[str | None]


class Extraction(TypedDict):
    """A variable the test file takes from a response body."""

    name: str
    property: str


class Step(TypedDict):
    """A step of the test file; a pause has no request members."""

    step_type: str
    skipped: NotRequired[bool]
    note: str
    method: str
    url: str
    headers: dict[str, list[str]]
    body: NotRequired[str | None]
    assertions: list[Assertion]
    variables: NotRequired[list[Extraction] | None]


class StepResult(TypedDict):
    """The result line of one request."""

    check: str
    result: str
    assertions: int
    status: int
    failed: list[str]


@dataclass(frozen=True)
class Response:
    """An answer of the host; document is None when the body is empty or no JSON."""

    status: int
    document: object
    elapsed_milliseconds: float


class Missing:
    """The value of a path that the document does not hold; JSON null is None."""


class UnsupportedError(Exception):
    """The test file uses a form this script does not know."""


def initial_variables(base_url: str, token: str) -> dict[str, str]:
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


def expand(text: str, variables: dict[str, str]) -> str:
    """Replace every {{name}}; a name without a value stops the run."""
    unknown = [name for name in VARIABLE.findall(text) if name not in variables]
    if unknown:
        raise UnsupportedError(f"the variable {unknown[0]} has no value")

    return VARIABLE.sub(lambda match: variables[match[1]], text)


def send(method: str, url: str, headers: dict[str, str], body: str | None = None) -> Response:
    """Send one request; an error status is an answer like any other."""
    # WHY: The file holds filters with raw spaces and quotes; its service encodes them before sending.
    target = urllib.parse.quote(url, safe=":/?&=%@")
    request = urllib.request.Request(target, data=body.encode() if body else None, headers=headers, method=method)
    started = time.monotonic()
    try:
        with urllib.request.urlopen(request, timeout=30, context=ssl.create_default_context()) as response:
            status: int = response.status
            data: bytes = response.read()
    except urllib.error.HTTPError as error:
        with error:
            status, data = error.code, error.read()

    elapsed = (time.monotonic() - started) * 1000
    try:
        return Response(status, json.loads(data) if data else None, elapsed)
    except ValueError:
        return Response(status, None, elapsed)


def read_path(document: object, path: str) -> object:
    """Return the value at a path such as Resources[0].name.familyName, or Missing."""
    value = document
    for name, index in PATH_PART.findall(path):
        if name and isinstance(value, dict):
            value = cast(dict[str, object], value).get(name, Missing)
        elif index and isinstance(value, list) and int(index) < len(cast(list[object], value)):
            value = cast(list[object], value)[int(index)]
        else:
            return Missing

    return value


def text_of(value: object) -> str:
    """Return a JSON value as the text the test file compares it with, so true equals "true"."""
    return value if isinstance(value, str) else json.dumps(value)


def number_of(value: object) -> float | None:
    """Return the value of a JSON number, or None; true and false are no numbers."""
    return value if isinstance(value, int | float) and not isinstance(value, bool) else None


def is_less(actual: object, expected: str) -> bool:
    """Return whether the value is a number below the expected one."""
    number = number_of(actual)

    return number is not None and number < float(expected)


def has_item(actual: object, expected: str) -> bool:
    """Return whether the value is an array with the expected item."""
    return isinstance(actual, list) and expected in map(text_of, cast(list[object], actual))


# WHY: A comparison missing from this table stops the run instead of counting as passed or failed.
COMPARISONS: dict[str, Callable[[object, str], bool]] = {
    "not_empty": lambda actual, _: actual is not Missing and actual not in (None, "", [], {}),
    "is_a_number": lambda actual, _: number_of(actual) is not None,
    "equal_number": lambda actual, expected: number_of(actual) == float(expected),
    "is_less_than": is_less,
    "equal": lambda actual, expected: actual is not Missing and text_of(actual) == expected,
    "has_value": has_item,
    "contains": lambda actual, expected: actual is not Missing and expected in text_of(actual),
}


def observed(assertion: Assertion, response: Response) -> object:
    """Return the value of the response that an assertion is about."""
    match assertion["source"]:
        case "response_status":
            return response.status
        case "response_time":
            return response.elapsed_milliseconds
        case "response_json":
            return read_path(response.document, assertion.get("property") or "")
        case source:
            raise UnsupportedError(f"the assertion source {source} is unknown")


def failure(assertion: Assertion, response: Response, variables: dict[str, str]) -> str | None:
    """Evaluate an assertion; return its text when the response does not fulfill it."""
    comparison, template = assertion["comparison"], assertion.get("value") or ""
    if comparison not in COMPARISONS:
        raise UnsupportedError(f"the comparison {comparison} is unknown")

    if COMPARISONS[comparison](observed(assertion, response), expand(template, variables)):
        return None

    # WHY: The template instead of the value, so no generated address reaches a report.
    return f"{assertion.get('property') or assertion['source']} {comparison} {template}".strip()


def run_step(step: Step, variables: dict[str, str]) -> StepResult:
    """Send the request of one step and return its result line; store the variables it extracts."""
    headers = {name: expand(", ".join(values), variables) for name, values in step["headers"].items()}
    body = expand(step.get("body") or "", variables)
    response = send(step["method"], expand(step["url"], variables), headers, body)
    failures = [failure(assertion, response, variables) for assertion in step["assertions"]]
    failed = [text for text in failures if text is not None]
    for extraction in step.get("variables") or []:
        value = read_path(response.document, extraction["property"])
        if value is not Missing:
            variables[extraction["name"]] = text_of(value)

    return {
        "check": " ".join(step["note"].split()),
        "result": "FAIL" if failed else "PASS",
        "assertions": len(step["assertions"]),
        "status": response.status,
        "failed": failed,
    }


def create_first_user(variables: dict[str, str]) -> None:
    """Create the user Okta requires before the test starts."""
    user: dict[str, Any] = {
        "schemas": [USER],
        "userName": "existing-user",
        "active": True,
        "name": {"givenName": "Existing", "familyName": "User"},
        "emails": [{"value": "existing-user@example.com", "type": "work", "primary": True}],
    }

    headers = {"Authorization": variables["auth"], "Content-Type": "application/scim+json"}
    response = send("POST", variables["SCIMBaseURL"] + "/Users", headers, json.dumps(user))
    if response.status not in (201, 409):
        raise UnsupportedError(f"the user the test needs was not created (HTTP {response.status})")


def run_steps(steps: list[Step], variables: dict[str, str]) -> list[StepResult]:
    """Run every request of the test file in order."""
    results: list[StepResult] = []
    for step in steps:
        if step["step_type"] == "pause":
            continue

        if step["step_type"] != "request" or step.get("skipped"):
            raise UnsupportedError(f"the step type {step['step_type']} is unknown or skipped")

        results.append(run_step(step, variables))

    return results


def main() -> None:
    """Run the test file and write the results."""
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("test_file", type=Path)
    parser.add_argument("results", type=Path)
    args = parser.parse_args()
    variables = initial_variables(os.environ["SCIM_BASE_URL"], os.environ["SCIM_AUTH_TOKEN"])
    try:
        create_first_user(variables)
        results = run_steps(json.loads(args.test_file.read_text(encoding="utf-8"))["steps"], variables)
    except UnsupportedError as error:
        print("okta-spec-test:", error, file=sys.stderr)
        sys.exit(2)

    args.results.write_text("".join(json.dumps(result) + "\n" for result in results), encoding="utf-8")
    sys.exit(any(result["result"] != "PASS" for result in results))


if __name__ == "__main__":
    main()
