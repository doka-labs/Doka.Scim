"""Prove what the reference host profile of the run promises, before any tester starts.

standard: discovery advertises no asynchronous requests and no security events, and a write that asks for an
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
import ssl
import sys
import time
from pathlib import Path
from urllib.parse import urlsplit

SETTINGS = json.loads(Path("/profile-check/settings.json").read_text())
RESULTS = Path("/results")
USER = "urn:ietf:params:scim:schemas:core:2.0:User"
CHECKER, FOREIGN = "profile-check", "profile-check-foreign"
NOTICE_URIS = ["urn:ietf:params:scim:event:prov:create:notice", "urn:ietf:params:scim:event:prov:put:notice",
               "urn:ietf:params:scim:event:prov:patch:notice", "urn:ietf:params:scim:event:prov:delete"]
ASYNC_RESPONSE = "urn:ietf:params:scim:event:misc:asyncresp"
CREATE_NOTICE = NOTICE_URIS[0]
WAIT_SECONDS = int(os.environ.get("PROFILE_CHECK_WAIT_SECONDS", "120"))


class Client:
    """Send requests over TLS that trust only the run's CA."""

    def __init__(self, host, port):
        """Keep the address and the TLS context."""
        self._host, self._port = host, port
        self._context = ssl.create_default_context(cafile="/profile-check/ca.crt")
        self._context.minimum_version = ssl.TLSVersion.TLSv1_2

    def send(self, method, path, token=None, body=None, headers=None):
        """Return status, headers and raw body of one request."""
        connection = http.client.HTTPSConnection(self._host, self._port, context=self._context, timeout=30)
        sent = {"Accept": "application/scim+json", **(headers or {})}
        if token:
            sent["Authorization"] = "Bearer " + token

        if body is not None:
            sent["Content-Type"] = "application/scim+json"

        connection.request(method, path, json.dumps(body) if body is not None else None, sent)
        response = connection.getresponse()
        raw = response.read()
        answer = response.status, {key.lower(): value for key, value in response.getheaders()}, raw
        connection.close()

        return answer


class Checks:
    """Collect named results; a failed check is recorded with its observation."""

    def __init__(self):
        """Start with no results."""
        self.results = []

    def expect(self, name, passed, observed):
        """Record one check and return whether it passed."""
        self.results.append({"check": name, "result": "PASS" if passed else "FAIL", "observed": observed})
        print(("PASS " if passed else "FAIL ") + name + ": " + observed, flush=True)

        return passed


def claims_of(token):
    """Return the payload claims of a compact SET without verifying it; the receiver verifies its copies."""
    payload = token.split(".")[1]

    return json.loads(base64.urlsafe_b64decode(payload + "=" * (-len(payload) % 4)))


def configuration(scim, base, token=None):
    """Return the ServiceProviderConfig a caller sees."""
    status, _, raw = scim.send("GET", base + "/ServiceProviderConfig", token)
    if status != 200:
        raise RuntimeError(f"ServiceProviderConfig returned {status}")

    return json.loads(raw)


def new_user():
    """Return a synthetic user with a unique userName."""
    return {"schemas": [USER], "userName": "profile-check-" + secrets.token_hex(6)}


def check_standard(checks, scim, base, tokens):
    """Synchronous profile: no security events, an asynchronous preference still yields 201."""
    for caller, token in (("anonymous", None), ("authorized", tokens[CHECKER])):
        events = configuration(scim, base, token).get("securityEvents")
        checks.expect(f"discovery ({caller}) advertises no securityEvents", events is None, json.dumps(events))

    user = new_user()
    status, headers, raw = scim.send("POST", base + "/Users", tokens[CHECKER], user,
                                     {"Prefer": "respond-async"})
    checks.expect("POST with Prefer: respond-async completes synchronously", status == 201, f"HTTP {status}")
    created = json.loads(raw) if status == 201 else {}
    status, _, raw = scim.send("GET", base + "/Users/" + str(created.get("id")), tokens[CHECKER])
    stored = json.loads(raw).get("userName") if status == 200 else None
    checks.expect("the created user is stored", stored == user["userName"], f"HTTP {status}")


def completion(scim, location_path, token):
    """Poll the Location until the result is no longer pending; return status, media type and body."""
    deadline = time.monotonic() + WAIT_SECONDS
    while True:
        status, headers, raw = scim.send("GET", location_path, token, headers={"Accept": "*/*"})
        if status != 202 or time.monotonic() > deadline:
            return status, headers.get("content-type", "").split(";")[0], raw

        time.sleep(0.5)


def delivered(receiver, token, user_id):
    """Wait until the receiver reports a verified create notice of the user; return the matching claims."""
    deadline = time.monotonic() + WAIT_SECONDS
    while True:
        status, _, raw = receiver.send("GET", "/received", token)
        if status == 200:
            for claims in json.loads(raw):
                uri = (claims.get("sub_id") or {}).get("uri", "")
                if CREATE_NOTICE in claims["events"] and uri.endswith("/Users/" + user_id):
                    return claims

        if time.monotonic() > deadline:
            return None

        time.sleep(0.5)


def check_extended(checks, scim, base, tokens):
    """Asynchronous profile: 202 with Location, authorized completion, final state, denial and a pushed event."""
    anonymous = configuration(scim, base).get("securityEvents") or {}
    authorized = configuration(scim, base, tokens[CHECKER]).get("securityEvents") or {}
    checks.expect("discovery (anonymous) advertises asyncRequest request",
                  anonymous.get("asyncRequest") == "request", json.dumps(anonymous))
    checks.expect("discovery (authorized) advertises asyncRequest request and the feed's event types",
                  authorized.get("asyncRequest") == "request" and authorized.get("eventUris") == NOTICE_URIS,
                  json.dumps(authorized))

    user = new_user()
    status, headers, raw = scim.send("POST", base + "/Users", tokens[CHECKER], user,
                                     {"Prefer": "respond-async"})
    txn, location = headers.get("set-txn", ""), headers.get("location", "")
    checks.expect("POST with Prefer: respond-async is accepted with 202, Set-Txn, Location and no body",
                  status == 202 and bool(txn) and location.endswith("/AsyncResults/" + txn) and not raw,
                  f"HTTP {status}, Location {location}")
    if status != 202:
        return

    path = urlsplit(location).path
    status, media, raw = completion(scim, path, tokens[CHECKER])
    result = (claims_of(raw.decode()).get("events") or {}).get(ASYNC_RESPONSE, {}) if status == 200 else {}
    user_id = str((result.get("response") or {}).get("id"))
    checks.expect("the requester fetches the signed completion at the Location",
                  status == 200 and media == "application/secevent+jwt" and result.get("status") == "201",
                  f"HTTP {status} {media}, operation status {result.get('status')}")

    status, _, raw = scim.send("GET", base + "/Users/" + user_id, tokens[CHECKER])
    stored = json.loads(raw).get("userName") if status == 200 else None
    checks.expect("the final state holds the created user", stored == user["userName"], f"HTTP {status}")

    status, _, _ = scim.send("GET", path, tokens[FOREIGN], headers={"Accept": "*/*"})
    checks.expect("a client of another tenant cannot fetch the result", status == 404, f"HTTP {status}")
    status, _, _ = scim.send("GET", path, headers={"Accept": "*/*"})
    checks.expect("an anonymous caller cannot fetch the result", status == 401, f"HTTP {status}")

    claims = delivered(Client("receiver", 9443), SETTINGS["receiver"], user_id)
    checks.expect("the receiver acknowledged a verified create notice of the user from the feed",
                  claims is not None,
                  "events " + ", ".join(sorted(claims["events"])) if claims else "no matching SET received")


def main():
    """Run the checks of the selected profile and write their results."""
    base_url = os.environ.get("SCIM_BASE_URL", "")
    parts = urlsplit(base_url)
    if parts.scheme != "https" or parts.path.rstrip("/") != "/scim/v2":
        sys.exit(f"check-profile: SCIM_BASE_URL must be https://<host>:<port>/scim/v2, got {base_url!r}")

    checks = Checks()
    scim = Client(parts.hostname, parts.port or 443)
    profile = SETTINGS["profile"]
    tokens = SETTINGS["tokens"]
    try:
        (check_extended if profile == "extended" else check_standard)(checks, scim, parts.path.rstrip("/"), tokens)
    except (OSError, RuntimeError, ValueError, KeyError, http.client.HTTPException) as error:
        checks.expect("the profile check ran to its end", False, type(error).__name__ + ": " + str(error))

    for file in RESULTS.glob("profile-check.json"):
        file.unlink()

    (RESULTS / "profile-check.json").write_text(json.dumps(
        {"nonce": SETTINGS["nonce"], "profile": profile, "checks": checks.results}, indent=2))
    failed = sum(check["result"] != "PASS" for check in checks.results)
    print(f"check-profile: {profile} profile, {len(checks.results)} checks, {failed} failed")


if __name__ == "__main__":
    main()
