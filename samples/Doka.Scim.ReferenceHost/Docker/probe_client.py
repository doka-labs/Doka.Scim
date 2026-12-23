"""The SCIM client of the probe: one pinned TLS connection per request and one bearer token per source.

Why Python: a client that is not built on .NET shows that the reference host works with an independent
implementation; it needs only the standard library.
"""

import hashlib
import http.client
import json
import ssl
from collections.abc import Mapping, Sequence
from dataclasses import dataclass
from pathlib import Path

from probe_messages import JsonObject, as_text, parse_object

BASE = "/scim/v2"
ENTRA = "entra"
OKTA = "okta"
# WHY: The source whose Entra compatibility binding the run activates; its requests change during the run.
ENABLED = "entra-profile"


@dataclass(frozen=True)
class Policy:
    """The SHA-256 pin of the host certificate and the bearer token of each source."""

    pin: str
    tokens: Mapping[str, str]


@dataclass(frozen=True)
class ScimRequest:
    """One SCIM request; without a source it is anonymous."""

    method: str
    path: str
    source: str | None
    payload: JsonObject | None = None
    if_match: str | None = None


def read_policy(path: Path) -> Policy:
    """Read the pin and the tokens from the settings file of the client."""
    settings = {name: as_text(value) for name, value in parse_object(path.read_text()).items()}

    return Policy(settings.pop("pin"), settings)


class ScimClient:
    """A SCIM client that pins the TLS certificate of the reference host and holds the source tokens.

    Every method takes the statuses it accepts and returns the JSON body of the answer, which is empty for a 204.
    """

    def __init__(self, policy: Policy, context: ssl.SSLContext) -> None:
        """Keep the certificate pin, the bearer tokens per source and the TLS context."""
        self._policy = policy
        self._context = context

    def get(self, path: str, source: str | None, *status: int) -> JsonObject:
        """Read a resource or a page; the ETag of a read resource must be its meta.version."""
        return self._send(ScimRequest("GET", path, source), status)

    def post(self, path: str, source: str, payload: JsonObject, *status: int) -> JsonObject:
        """Create a resource or send a search or bulk request."""
        return self._send(ScimRequest("POST", path, source, payload), status)

    def put(self, path: str, source: str, payload: JsonObject, *status: int) -> JsonObject:
        """Replace a resource."""
        return self._send(ScimRequest("PUT", path, source, payload), status)

    def patch(
        self, path: str, source: str, payload: JsonObject, *status: int, if_match: str | None = None
    ) -> JsonObject:
        """Change a resource, optionally only in the given version."""
        return self._send(ScimRequest("PATCH", path, source, payload, if_match), status)

    def delete(self, path: str, source: str, *status: int, if_match: str) -> JsonObject:
        """Delete a resource in the given version."""
        return self._send(ScimRequest("DELETE", path, source, if_match=if_match), status)

    def _send(self, request: ScimRequest, status: Sequence[int]) -> JsonObject:
        """Send one request over the pinned TLS connection and return the JSON body of the expected answer."""
        connection = http.client.HTTPSConnection("scim", 8443, context=self._context)
        try:
            connection.connect()
            # WHY: The host certificate is issued for the private network only; the pin proves which host answered.
            certificate = connection.sock.getpeercert(binary_form=True)
            assert certificate is not None, "SCIM TLS connection has no certificate"
            assert hashlib.sha256(certificate).hexdigest() == self._policy.pin, "SCIM TLS certificate differs from pin"
            body = json.dumps(request.payload) if request.payload is not None else None
            connection.request(request.method, BASE + request.path, body, self._headers(request))

            return read_answer(request, connection.getresponse(), status)
        finally:
            connection.close()

    def _headers(self, request: ScimRequest) -> dict[str, str]:
        """Return the headers that the fields of the request call for."""
        headers = {"Accept": "application/scim+json"}
        if request.if_match is not None:
            headers["If-Match"] = request.if_match

        if request.source is not None:
            headers["Authorization"] = "Bearer " + self._policy.tokens[request.source]

        if request.payload is not None:
            headers["Content-Type"] = "application/scim+json"

        return headers


def read_answer(request: ScimRequest, reply: http.client.HTTPResponse, status: Sequence[int]) -> JsonObject:
    """Return the JSON body of an answer with one of the expected statuses.

    A 204 has no body, and a read answer carries meta.version as its ETag.
    """
    raw = reply.read()
    if reply.status not in status:
        category = parse_object(raw).get("scimType") if raw.startswith(b"{") else None
        path = request.path.partition("?")[0]
        raise RuntimeError(f"{request.method} {path} returned {reply.status} ({category}), expected {[*status]}")

    if reply.status == 204:
        assert not raw

    body = parse_object(raw) if raw else {}
    meta = body.get("meta")
    if request.method == "GET" and reply.status == 200 and isinstance(meta, dict) and "version" in meta:
        assert reply.getheader("ETag") == meta["version"]

    return body
