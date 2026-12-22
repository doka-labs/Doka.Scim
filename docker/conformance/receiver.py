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
import ssl
import subprocess
import tempfile
import threading
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path

MATERIAL = Path("/receiver")
SETTINGS = json.loads((MATERIAL / "receiver.json").read_text())
MAX_BYTES = 1024 * 1024
RECEIVED = []
LOCK = threading.Lock()


class Rejected(Exception):
    """A SET the receiver does not accept; the code is the RFC 8935 error code."""

    def __init__(self, code):
        super().__init__(code)
        self.code = code


def decode(segment):
    """Decode one unpadded base64url segment of a compact JWS."""
    return base64.urlsafe_b64decode(segment + "=" * (-len(segment) % 4))


def der_signature(raw):
    """Return the DER form OpenSSL expects of a raw ES256 signature (r and s, 32 bytes each)."""

    def integer(value):
        value = value.lstrip(b"\0") or b"\0"
        if value[0] & 0x80:
            value = b"\0" + value

        return b"\x02" + bytes([len(value)]) + value

    body = integer(raw[:32]) + integer(raw[32:])

    return b"\x30" + bytes([len(body)]) + body


def verify(token):
    """Return the claims of a SET signed by the host's key for this feed's audience, or raise Rejected."""
    try:
        header_part, payload_part, signature_part = token.split(".")
        header = json.loads(decode(header_part))
        signature = decode(signature_part)
        claims = json.loads(decode(payload_part))
    except ValueError as error:
        raise Rejected("invalid_request") from error

    if header.get("alg") != "ES256" or len(signature) != 64:
        raise Rejected("invalid_key")

    with tempfile.NamedTemporaryFile() as file:
        file.write(der_signature(signature))
        file.flush()
        checked = subprocess.run(
            ["openssl", "dgst", "-sha256", "-verify", str(MATERIAL / "set-signing.pub.pem"), "-signature",
             file.name],
            input=(header_part + "." + payload_part).encode(),
            capture_output=True,
            check=False)

    if checked.returncode != 0:
        raise Rejected("invalid_key")

    audience = claims.get("aud")
    audiences = audience if isinstance(audience, list) else [audience]
    if claims.get("iss") != SETTINGS["issuer"] or SETTINGS["audience"] not in audiences:
        raise Rejected("invalid_audience" if claims.get("iss") == SETTINGS["issuer"] else "invalid_issuer")

    if not isinstance(claims.get("events"), dict):
        raise Rejected("invalid_request")

    return claims


class Handler(BaseHTTPRequestHandler):
    """Accept pushed SETs on /events and list them on /received."""

    def authorized(self):
        """Return whether the request carries the feed's bearer token."""
        expected = "Bearer " + SETTINGS["token"]

        return hmac.compare_digest(self.headers.get("Authorization", "").encode(), expected.encode())

    def answer(self, status, document=None):
        """Send a status with an optional JSON body."""
        body = json.dumps(document).encode() if document is not None else b""
        self.send_response(status)
        if document is not None:
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Language", "en")

        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_POST(self):
        """Verify and acknowledge one pushed SET."""
        if self.path != "/events":
            self.answer(404)
            return

        if not self.authorized():
            self.answer(401)
            return

        length = int(self.headers.get("Content-Length") or 0)
        if self.headers.get_content_type() != "application/secevent+jwt" or not 0 < length <= MAX_BYTES:
            self.answer(400, {"err": "invalid_request", "description": "Expected one application/secevent+jwt."})
            return

        try:
            claims = verify(self.rfile.read(length).decode("ascii"))
        except (Rejected, UnicodeDecodeError) as error:
            code = error.code if isinstance(error, Rejected) else "invalid_request"
            self.answer(400, {"err": code, "description": "The SET was not accepted."})
            return

        with LOCK:
            RECEIVED.append(claims)
            if os.environ.get("RECEIVER_LOG"):
                with open(os.environ["RECEIVER_LOG"], "a", encoding="utf-8") as log:
                    log.write(json.dumps(claims) + "\n")

        self.answer(202)

    def do_GET(self):
        """List the verified claims of every SET received so far."""
        if self.path != "/received":
            self.answer(404)
        elif not self.authorized():
            self.answer(401)
        else:
            with LOCK:
                self.answer(200, list(RECEIVED))

    def log_message(self, fmt, *args):
        """Keep the request log out of the run output."""
        pass


def main():
    """Serve the receiver over TLS until the container stops."""
    context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    context.minimum_version = ssl.TLSVersion.TLSv1_2
    context.load_cert_chain(str(MATERIAL / "receiver.crt"), str(MATERIAL / "receiver.key"))
    with ThreadingHTTPServer(("0.0.0.0", 9443), Handler) as server:
        server.socket = context.wrap_socket(server.socket, server_side=True)
        print("receiver: listening on https://receiver:9443/events", flush=True)
        server.serve_forever()


if __name__ == "__main__":
    main()
