"""A minimal HTTPS client for the checks of the containerized reference host.

Why Python: an independent client that is not built on .NET; it needs only the standard library.
"""

import http.client
import json
import os
import ssl
import sys
from dataclasses import dataclass
from pathlib import Path
from urllib.parse import SplitResult, urlsplit

SCIM_JSON = "application/scim+json"


@dataclass(frozen=True)
class Response:
    """The status, the headers with lowercase names and the raw body of one answer."""

    status: int
    headers: dict[str, str]
    body: bytes


class HttpsClient:
    """Send requests to one service over TLS that trusts only the run's CA and checks the service name."""

    def __init__(self, host: str, port: int, ca_file: Path) -> None:
        """Keep the address and the TLS context."""
        self.host = host
        self.port = port
        self.context = ssl.create_default_context(cafile=str(ca_file))
        self.context.minimum_version = ssl.TLSVersion.TLSv1_2

    def get(self, path: str, token: str | None = None, accept: str = SCIM_JSON) -> Response:
        """Send one GET."""
        return self._send("GET", path, None, headers(token, Accept=accept))

    def post(self, path: str, token: str, document: object, prefer: str) -> Response:
        """Send one SCIM document with the given Prefer header."""
        sent = headers(token, Accept=SCIM_JSON, Prefer=prefer) | {"Content-Type": SCIM_JSON}

        return self._send("POST", path, json.dumps(document), sent)

    def _send(self, method: str, path: str, body: str | None, sent: dict[str, str]) -> Response:
        """Send one request over a connection of its own."""
        connection = http.client.HTTPSConnection(self.host, self.port, context=self.context, timeout=30)
        try:
            connection.request(method, path, body, sent)
            response = connection.getresponse()

            return Response(
                response.status, {name.lower(): value for name, value in response.getheaders()}, response.read()
            )
        finally:
            connection.close()


def headers(token: str | None, **values: str) -> dict[str, str]:
    """Return the given headers, with the bearer token when there is one."""
    return values if token is None else {**values, "Authorization": f"Bearer {token}"}


def host_address(script: str) -> SplitResult:
    """Return the parts of the configured SCIM base URL; an empty or foreign URL stops the script."""
    url = os.environ.get("SCIM_BASE_URL", "")
    parts = urlsplit(url)
    if parts.scheme != "https" or not parts.hostname or parts.path.rstrip("/") != "/scim/v2":
        sys.exit(f"{script}: SCIM_BASE_URL must be the reference host's https://<host>:<port>/scim/v2, got {url!r}")

    return parts


def host_client(address: SplitResult, ca_file: Path) -> HttpsClient:
    """Return a client for the host of the SCIM base URL."""
    return HttpsClient(address.hostname or "", address.port or 443, ca_file)
