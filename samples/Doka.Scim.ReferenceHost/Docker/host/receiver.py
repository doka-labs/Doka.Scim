"""Receive the Security Event Tokens that the reference host pushes to its feed (RFC 8935).

The receiver listens over TLS on port 9443 with a certificate of the run's CA. POST /events accepts a SET only
with the feed's bearer token and the media type application/secevent+jwt, verifies its ES256 signature against
the host's public SET key and its issuer and audience, and acknowledges it with an empty 202. A rejected SET gets
400 with the RFC 8935 error object. GET /received returns the verified claims with the same bearer token, so the
profile check can prove a delivery. With RECEIVER_LOG set, every verified SET is also appended to that file.

Why Python: an independent receiver that is not built on .NET; it needs only the standard library and the
OpenSSL command line of the image, which checks the signature.
"""

import base64
import hmac
import json
import os
import socket
import ssl
import subprocess
import tempfile
import threading
from functools import partial
from http import HTTPStatus
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from typing import Any, TypedDict, override

MATERIAL = Path("/receiver")
MAX_BYTES = 1024 * 1024

type Claims = dict[str, Any]


class ReceiverSettings(TypedDict):
    """The content of receiver.json."""

    token: str
    issuer: str
    audience: str


class RejectedError(Exception):
    """A SET the receiver does not accept; the code is the RFC 8935 error code."""

    def __init__(self, code: str) -> None:
        """Keep the error code for the answer."""
        super().__init__(code)
        self.code = code


def decode(segment: str) -> bytes:
    """Decode one unpadded base64url segment of a compact JWS."""
    return base64.urlsafe_b64decode(segment + "=" * (-len(segment) % 4))


def der_integer(value: bytes) -> bytes:
    """Return the DER form of an unsigned big-endian integer."""
    value = value.lstrip(b"\0") or b"\0"
    if value[0] & 0x80:
        value = b"\0" + value

    return b"\x02" + bytes([len(value)]) + value


def der_signature(raw: bytes) -> bytes:
    """Return the DER form OpenSSL expects of a raw ES256 signature (r and s, 32 bytes each)."""
    body = der_integer(raw[:32]) + der_integer(raw[32:])

    return b"\x30" + bytes([len(body)]) + body


def is_signed_by_host(signed: str, signature: bytes) -> bool:
    """Return whether the raw ES256 signature of the text verifies with the host's public key."""
    with tempfile.NamedTemporaryFile() as file:
        file.write(der_signature(signature))
        file.flush()
        key = str(MATERIAL / "set-signing.pub.pem")
        checked = subprocess.run(
            ["openssl", "dgst", "-sha256", "-verify", key, "-signature", file.name],
            input=signed.encode(),
            capture_output=True,
            check=False,
        )

    return checked.returncode == 0


def verify(token: str, settings: ReceiverSettings) -> Claims:
    """Return the claims of a SET signed by the host's key for this feed's audience, or raise RejectedError."""
    try:
        header_part, payload_part, signature_part = token.split(".")
        header: dict[str, Any] = json.loads(decode(header_part))
        signature = decode(signature_part)
        claims: Claims = json.loads(decode(payload_part))
    except ValueError as error:
        raise RejectedError("invalid_request") from error

    if header.get("alg") != "ES256" or len(signature) != 64:
        raise RejectedError("invalid_key")

    if not is_signed_by_host(f"{header_part}.{payload_part}", signature):
        raise RejectedError("invalid_key")

    if claims.get("iss") != settings["issuer"]:
        raise RejectedError("invalid_issuer")

    audience = claims.get("aud")
    if settings["audience"] != audience and not (isinstance(audience, list) and settings["audience"] in audience):
        raise RejectedError("invalid_audience")

    if not isinstance(claims.get("events"), dict):
        raise RejectedError("invalid_request")

    return claims


class ReceivedEvents:
    """The verified claims of every SET received so far, shared by the request threads."""

    def __init__(self, log: Path | None) -> None:
        """Start empty; with a log file every SET is also appended to it."""
        self._claims: list[Claims] = []
        self._lock = threading.Lock()
        self._log = log

    def add(self, claims: Claims) -> None:
        """Keep the claims of one SET."""
        with self._lock:
            self._claims.append(claims)
            if self._log is not None:
                with self._log.open("a", encoding="utf-8") as log:
                    log.write(json.dumps(claims) + "\n")

    def snapshot(self) -> list[Claims]:
        """Return the claims received up to now."""
        with self._lock:
            return list(self._claims)


class Handler(BaseHTTPRequestHandler):
    """Accept pushed SETs on /events and list them on /received."""

    def __init__(
        self,
        settings: ReceiverSettings,
        received: ReceivedEvents,
        request: socket.socket,
        client_address: tuple[str, int],
        server: ThreadingHTTPServer,
    ) -> None:
        """Keep the settings and the shared events, then handle the request."""
        # WHY: The base constructor already handles the request, so the values must be set before it runs.
        self._settings = settings
        self._received = received
        super().__init__(request, client_address, server)

    def do_POST(self) -> None:
        """Verify and acknowledge one pushed SET."""
        if self.path != "/events":
            self._answer(HTTPStatus.NOT_FOUND)
        elif not self._authorized():
            self._answer(HTTPStatus.UNAUTHORIZED)
        else:
            self._receive()

    def do_GET(self) -> None:
        """List the verified claims of every SET received so far."""
        if self.path != "/received":
            self._answer(HTTPStatus.NOT_FOUND)
        elif not self._authorized():
            self._answer(HTTPStatus.UNAUTHORIZED)
        else:
            self._answer(HTTPStatus.OK, self._received.snapshot())

    @override
    def log_message(self, format: str, *args: object) -> None:
        """Keep the request log out of the run output."""

    def _receive(self) -> None:
        """Verify the SET in the request body and answer 202, or 400 with the RFC 8935 error object."""
        length = int(self.headers.get("Content-Length") or 0)
        if self.headers.get_content_type() != "application/secevent+jwt" or not 0 < length <= MAX_BYTES:
            self._reject("invalid_request", "Expected one application/secevent+jwt.")
            return

        try:
            claims = verify(self.rfile.read(length).decode("ascii"), self._settings)
        except (RejectedError, UnicodeDecodeError) as error:
            code = error.code if isinstance(error, RejectedError) else "invalid_request"
            self._reject(code, "The SET was not accepted.")

            return

        self._received.add(claims)
        self._answer(HTTPStatus.ACCEPTED)

    def _authorized(self) -> bool:
        """Return whether the request carries the feed's bearer token."""
        expected = "Bearer " + self._settings["token"]

        return hmac.compare_digest(self.headers.get("Authorization", "").encode(), expected.encode())

    def _reject(self, code: str, description: str) -> None:
        """Answer 400 with an RFC 8935 error object."""
        self._answer(HTTPStatus.BAD_REQUEST, {"err": code, "description": description})

    def _answer(self, status: HTTPStatus, document: object = None) -> None:
        """Send a status with an optional JSON body."""
        body = b"" if document is None else json.dumps(document).encode()
        self.send_response(status)
        if document is not None:
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Language", "en")

        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)


def main() -> None:
    """Serve the receiver over TLS until the container stops."""
    settings: ReceiverSettings = json.loads((MATERIAL / "receiver.json").read_text())
    log = os.environ.get("RECEIVER_LOG")
    context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    context.minimum_version = ssl.TLSVersion.TLSv1_2
    context.load_cert_chain(MATERIAL / "receiver.crt", MATERIAL / "receiver.key")
    handler = partial(Handler, settings, ReceivedEvents(Path(log) if log else None))
    with ThreadingHTTPServer(("0.0.0.0", 9443), handler) as server:
        server.socket = context.wrap_socket(server.socket, server_side=True)
        print("receiver: listening on https://receiver:9443/events", flush=True)
        server.serve_forever()


if __name__ == "__main__":
    main()
