"""Serve the OIDC discovery document and the signing keys of the test issuer over TLS on port 9443.

Usage: python issuer.py

The container mounts the issuer's certificate, its private key and the JWK set at /identity.

Why Python: the issuer is not built on .NET, which shows that the reference host works with an independent identity
provider; it needs only the standard library.
"""

import json
import ssl
from collections.abc import Mapping
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from typing import override

ISSUER = "https://issuer:9443"
IDENTITY = Path("/identity")


def read_documents() -> dict[str, object]:
    """Return the served documents by request path."""
    keys: object = json.loads((IDENTITY / "keys.json").read_text())

    return {
        "/.well-known/openid-configuration": {"issuer": ISSUER, "jwks_uri": f"{ISSUER}/keys"},
        "/keys": keys,
    }


def create_handler(documents: Mapping[str, object]) -> type[BaseHTTPRequestHandler]:
    """Return a request handler class that serves the documents as JSON."""
    bodies = {path: json.dumps(document).encode() for path, document in documents.items()}

    class Handler(BaseHTTPRequestHandler):
        """Answer GET with one of the static documents and 404 otherwise."""

        def do_GET(self) -> None:
            """Send the requested document as JSON."""
            body = bodies.get(self.path)
            if body is None:
                self.send_error(404)
                return

            self.send_response(200)
            self.send_header("Content-Type", "application/json")
            self.send_header("Content-Length", str(len(body)))
            self.end_headers()
            self.wfile.write(body)

        @override
        def log_message(self, format: str, *args: object) -> None:
            """Keep the request log out of the example output."""

    return Handler


def main() -> None:
    """Serve the documents until the container stops."""
    handler = create_handler(read_documents())
    context = ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER)
    context.minimum_version = ssl.TLSVersion.TLSv1_2
    context.load_cert_chain(IDENTITY / "issuer.crt", IDENTITY / "issuer.key")
    with ThreadingHTTPServer(("0.0.0.0", 9443), handler) as server:
        server.socket = context.wrap_socket(server.socket, server_side=True)
        server.serve_forever()


if __name__ == "__main__":
    main()
