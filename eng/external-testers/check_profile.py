"""Prove what the reference host profile of the run promises, before any tester starts.

standard and entra: discovery advertises no asynchronous requests and no security events, and a write that asks for an
asynchronous answer completes synchronously with 201 and a stored resource.

extended: discovery advertises asyncRequest "request" and the event types of the checker's feed; a write that
asks for an asynchronous answer is accepted with 202, Set-Txn and a Location, the checker fetches the signed
completion there, the created user is stored, a client of another tenant gets 404 and an anonymous caller 401 at
the same Location, and the receiver acknowledged a create notice of that user from the checker's feed.

Every result is written to /results/profile-check.json. The script ends with exit 0 so that the testers still
run and leave their diagnostics; report.py fails the run when a check failed or the file is missing, because the
testers' counts of a profile are meaningless when the profile itself is not in place.

Why Python: like the gate, an independent client that needs only the standard library.
"""

import base64
import http.client
import json
import os
import secrets
import time
from dataclasses import dataclass
from pathlib import Path
from typing import Any, TypedDict
from urllib.parse import urlsplit

from scim_client import HttpsClient, Response, host_address, host_client

MATERIAL = Path("/profile-check")
RESULTS = Path("/results")
BASE = "/scim/v2"
USER = "urn:ietf:params:scim:schemas:core:2.0:User"
CHECKER, FOREIGN = "profile-check", "profile-check-foreign"
CREATE_NOTICE = "urn:ietf:params:scim:event:prov:create:notice"
NOTICE_URIS = [
    CREATE_NOTICE,
    "urn:ietf:params:scim:event:prov:put:notice",
    "urn:ietf:params:scim:event:prov:patch:notice",
    "urn:ietf:params:scim:event:prov:delete",
]

ASYNC_RESPONSE = "urn:ietf:params:scim:event:misc:asyncresp"


class CheckSettings(TypedDict):
    """The content of profile-check/settings.json this script reads."""

    nonce: str
    profile: str
    tokens: dict[str, str]
    receiver: str


class EventClaims(TypedDict, total=False):
    """The claims of a SET this script reads."""

    sub_id: dict[str, str]
    events: dict[str, dict[str, Any]]


class CheckResult(TypedDict):
    """One entry of the checks list in profile-check.json."""

    check: str
    result: str
    observed: str


class Checks:
    """Collect named results; a failed check is recorded with its observation."""

    def __init__(self) -> None:
        """Start with no results."""
        self.results: list[CheckResult] = []

    def expect(self, name: str, passed: bool, observed: str) -> None:
        """Record and print one check."""
        result = "PASS" if passed else "FAIL"
        self.results.append({"check": name, "result": result, "observed": observed})
        print(f"{result} {name}: {observed}", flush=True)


@dataclass(frozen=True)
class SecurityEvents:
    """The securityEvents attribute a ServiceProviderConfig advertises; text is its JSON form."""

    async_request: str | None
    event_uris: list[str] | None
    text: str


@dataclass(frozen=True)
class Completion:
    """The outcome of an asynchronous request as its completion SET reports it."""

    status: str | None
    user_id: str


class ProfileCheck:
    """The checks of one profile against the host and the receiver."""

    def __init__(self, checks: Checks, host: HttpsClient, settings: CheckSettings) -> None:
        """Keep the result list, the client of the host and the tokens of the run."""
        self._checks = checks
        self._host = host
        self._token = settings["tokens"][CHECKER]
        self._foreign_token = settings["tokens"][FOREIGN]
        self._receiver_token = settings["receiver"]
        self._wait_seconds = int(os.environ.get("PROFILE_CHECK_WAIT_SECONDS", "120"))

    def standard(self) -> None:
        """Check the synchronous profile: no security events, an asynchronous preference still yields 201."""
        for caller, token in (("anonymous", None), ("authorized", self._token)):
            events = self._security_events(token)
            self._checks.expect(
                f"discovery ({caller}) advertises no securityEvents", events is None, events.text if events else "null"
            )

        user_name, response = self._create_user()
        created = response.status == 201
        self._checks.expect(
            "POST with Prefer: respond-async completes synchronously", created, f"HTTP {response.status}"
        )

        self._expect_stored(
            "the created user is stored", str(json.loads(response.body).get("id")) if created else "None", user_name
        )

    def extended(self) -> None:
        """Check the asynchronous profile: discovery, acceptance, completion, denial and a pushed event."""
        self._check_discovery()
        user_name, response = self._create_user()
        transaction, location = response.headers.get("set-txn", ""), response.headers.get("location", "")
        located = bool(transaction) and location.endswith("/AsyncResults/" + transaction)
        self._checks.expect(
            "POST with Prefer: respond-async is accepted with 202, Set-Txn, Location and no body",
            response.status == 202 and located and not response.body,
            f"HTTP {response.status}, Location {location}",
        )

        if response.status != 202:
            return

        path = urlsplit(location).path
        user_id = self._check_completion(path)
        self._expect_stored("the final state holds the created user", user_id, user_name)
        self._check_denials(path)
        self._check_delivery(user_id)

    def _security_events(self, token: str | None) -> SecurityEvents | None:
        """Return the securityEvents attribute a caller sees in the ServiceProviderConfig."""
        response = self._host.get(BASE + "/ServiceProviderConfig", token)
        if response.status != 200:
            raise RuntimeError(f"ServiceProviderConfig returned {response.status}")

        events: dict[str, Any] | None = json.loads(response.body).get("securityEvents")
        if events is None:
            return None

        return SecurityEvents(events.get("asyncRequest"), events.get("eventUris"), json.dumps(events))

    def _create_user(self) -> tuple[str, Response]:
        """Create a synthetic user with a preference for an asynchronous answer; return its userName and the answer."""
        user_name = "profile-check-" + secrets.token_hex(6)
        user = {"schemas": [USER], "userName": user_name}

        return user_name, self._host.post(BASE + "/Users", self._token, user, prefer="respond-async")

    def _expect_stored(self, check: str, user_id: str, user_name: str) -> None:
        """Check that the host returns the user under its ID."""
        response = self._host.get(f"{BASE}/Users/{user_id}", self._token)
        stored = json.loads(response.body).get("userName") if response.status == 200 else None
        self._checks.expect(check, stored == user_name, f"HTTP {response.status}")

    def _check_discovery(self) -> None:
        """Check what an anonymous and an authorized caller learn about security events."""
        absent = SecurityEvents(None, None, "{}")
        anonymous = self._security_events(None) or absent
        authorized = self._security_events(self._token) or absent
        self._checks.expect(
            "discovery (anonymous) advertises asyncRequest request",
            anonymous.async_request == "request",
            anonymous.text,
        )

        self._checks.expect(
            "discovery (authorized) advertises asyncRequest request and the feed's event types",
            authorized.async_request == "request" and authorized.event_uris == NOTICE_URIS,
            authorized.text,
        )

    def _check_completion(self, path: str) -> str:
        """Wait for the result of the asynchronous request, check it and return the ID of the created user."""
        deadline = time.monotonic() + self._wait_seconds
        while True:
            response = self._host.get(path, self._token, accept="*/*")
            if response.status != 202 or time.monotonic() > deadline:
                break

            time.sleep(0.5)

        media_type = response.headers.get("content-type", "").split(";")[0]
        result = read_completion(response.body.decode()) if response.status == 200 else Completion(None, "None")
        self._checks.expect(
            "the requester fetches the signed completion at the Location",
            response.status == 200 and media_type == "application/secevent+jwt" and result.status == "201",
            f"HTTP {response.status} {media_type}, operation status {result.status}",
        )

        return result.user_id

    def _check_denials(self, path: str) -> None:
        """Check that nobody but the requester can fetch the result."""
        foreign = self._host.get(path, self._foreign_token, accept="*/*").status
        self._checks.expect("a client of another tenant cannot fetch the result", foreign == 404, f"HTTP {foreign}")

        anonymous = self._host.get(path, accept="*/*").status
        self._checks.expect("an anonymous caller cannot fetch the result", anonymous == 401, f"HTTP {anonymous}")

    def _check_delivery(self, user_id: str) -> None:
        """Check that the receiver acknowledged a create notice of the user."""
        events = self._delivered_events(user_id)
        self._checks.expect(
            "the receiver acknowledged a verified create notice of the user from the feed",
            events is not None,
            "no matching SET received" if events is None else "events " + ", ".join(events),
        )

    def _delivered_events(self, user_id: str) -> list[str] | None:
        """Wait until the receiver reports a create notice of the user; return the sorted event types of the SET."""
        receiver = HttpsClient("receiver", 9443, MATERIAL / "ca.crt")
        deadline = time.monotonic() + self._wait_seconds
        while True:
            response = receiver.get("/received", self._receiver_token)
            received: list[EventClaims] = json.loads(response.body) if response.status == 200 else []
            for claims in received:
                uri = claims.get("sub_id", {}).get("uri", "")
                events = claims.get("events", {})
                if CREATE_NOTICE in events and uri.endswith("/Users/" + user_id):
                    return sorted(events)

            if time.monotonic() > deadline:
                return None

            time.sleep(0.5)


def read_completion(token: str) -> Completion:
    """Read the outcome from a compact completion SET without verifying the signature."""
    # WHY: The receiver verifies the signatures of the SETs it gets; this check only reads the reported outcome.
    payload = token.split(".")[1]
    claims: EventClaims = json.loads(base64.urlsafe_b64decode(payload + "=" * (-len(payload) % 4)))
    result = claims.get("events", {}).get(ASYNC_RESPONSE, {})
    response: dict[str, Any] = result.get("response", {})

    return Completion(result.get("status"), str(response.get("id")))


def main() -> None:
    """Run the checks of the selected profile and write their results."""
    address = host_address("check-profile")
    settings: CheckSettings = json.loads((MATERIAL / "settings.json").read_text())
    profile = settings["profile"]
    checks = Checks()
    check = ProfileCheck(checks, host_client(address, MATERIAL / "ca.crt"), settings)
    try:
        if profile == "extended":
            check.extended()
        else:
            check.standard()
    except (OSError, RuntimeError, ValueError, KeyError, http.client.HTTPException) as error:
        checks.expect("the profile check ran to its end", False, f"{type(error).__name__}: {error}")

    document = {"nonce": settings["nonce"], "profile": profile, "checks": checks.results}
    (RESULTS / "profile-check.json").write_text(json.dumps(document, indent=2))
    failed = sum(result["result"] != "PASS" for result in checks.results)
    print(f"check-profile: {profile} profile, {len(checks.results)} checks, {failed} failed")


if __name__ == "__main__":
    main()
