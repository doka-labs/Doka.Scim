"""Check that the reference host is ready and reached as intended before any tester starts.

The gate waits for the host, verifies its certificate chain and service name, rejects an anonymous request and
proves that every tester token reaches /scim/v2 under its own binding. It also compares the attributes the host
serves in /Schemas with the field grants of the material, so a drifted grant list fails here and not as a
flood of authorization failures in the testers.

Why Python: the testers use different stacks; this independent client needs only the standard library.
"""

import http.client
import json
import os
import socket
import ssl
import sys
import time
from pathlib import Path
from urllib.parse import urlsplit

SETTINGS = json.loads(Path("/gate/settings.json").read_text())
RESOURCE_SCHEMAS = {
    "urn:ietf:params:scim:schemas:core:2.0:User",
    "urn:ietf:params:scim:schemas:core:2.0:Group",
    "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User",
    "urn:example:scim:schemas:extension:assignment:2.0:User",
}


def base_url():
    """Return the parts of the configured SCIM base URL; an empty or foreign URL stops the run."""
    url = os.environ.get("SCIM_BASE_URL", "")
    parts = urlsplit(url)
    if parts.scheme != "https" or not parts.hostname or parts.path.rstrip("/") != "/scim/v2":
        sys.exit(f"gate: SCIM_BASE_URL must be the reference host's https://<host>:<port>/scim/v2, got {url!r}")

    return parts


def context():
    """Return a TLS client context that trusts only the run's CA and checks the service name."""
    ctx = ssl.create_default_context(cafile="/gate/ca.crt")
    ctx.minimum_version = ssl.TLSVersion.TLSv1_2

    return ctx


def request(parts, path, token=None):
    """Send one GET and return the status and the parsed JSON body, or None for another content type."""
    connection = http.client.HTTPSConnection(parts.hostname, parts.port or 443, context=context(), timeout=30)
    headers = {"Accept": "application/scim+json"}
    if token:
        headers["Authorization"] = "Bearer " + token

    connection.request("GET", parts.path.rstrip("/") + path, headers=headers)
    response = connection.getresponse()
    body = response.read()
    connection.close()
    try:
        return response.status, json.loads(body) if body else None
    except ValueError:
        return response.status, None


def accepts_wrong_name(parts):
    """Return whether a TLS handshake with the host succeeds while expecting another service name."""
    with socket.create_connection((parts.hostname, parts.port or 443), timeout=30) as sock:
        try:
            with context().wrap_socket(sock, server_hostname="not-the-scim-host"):
                return True
        except ssl.SSLCertVerificationError:
            return False


def wait_for_host(parts):
    """Wait until the host answers the public configuration; give up after the configured time."""
    deadline = time.monotonic() + int(os.environ.get("GATE_WAIT_SECONDS", "300"))
    while True:
        try:
            status, _ = request(parts, "/ServiceProviderConfig")
            if status == 200:
                return

            failure = f"status {status}"
        except (OSError, http.client.HTTPException) as error:
            if isinstance(error, ssl.SSLCertVerificationError):
                sys.exit(f"gate: the host certificate does not verify against the run's CA: {error}")

            failure = type(error).__name__

        if time.monotonic() > deadline:
            sys.exit(f"gate: the host did not become ready ({failure})")

        time.sleep(2)


# WHY: The core schemas list the common attributes id and meta (RFC 7643 section 3.1). The provider assigns them
# and returns them to every reader of the resource, so they need no field grant.
COMMON_UNGRANTED = {"id", "meta"}


def attribute_paths(schema):
    """Yield every attribute and sub-attribute path of a schema resource that a field grant decides."""
    for attribute in schema.get("attributes", []):
        if attribute["name"] in COMMON_UNGRANTED:
            continue

        yield attribute["name"]
        for sub in attribute.get("subAttributes", []):
            yield attribute["name"] + "." + sub["name"]


def check_grants(parts, token):
    """Fail when the host serves a resource attribute that the material does not grant."""
    status, body = request(parts, "/Schemas", token)
    if status != 200:
        sys.exit(f"gate: /Schemas returned {status} for a tester token")

    granted = {field.lower() for field in SETTINGS["read"]}
    served = [schema for schema in body.get("Resources", []) if schema.get("id") in RESOURCE_SCHEMAS]
    if {schema["id"] for schema in served} != RESOURCE_SCHEMAS:
        sys.exit("gate: /Schemas does not list the expected resource schemas")

    missing = sorted(
        schema["id"] + ":" + path
        for schema in served
        for path in attribute_paths(schema)
        if (schema["id"] + ":" + path).lower() not in granted)

    if missing:
        sys.exit("gate: the material grants do not cover these served attributes: " + ", ".join(missing))


def main():
    """Run the readiness, transport, authentication and binding checks."""
    parts = base_url()
    wait_for_host(parts)
    if accepts_wrong_name(parts):
        sys.exit("gate: a TLS handshake under a wrong service name was accepted")

    status, _ = request(parts, "/Users?count=0")
    if status != 401:
        sys.exit(f"gate: an anonymous user search returned {status} instead of 401")

    for name, token in SETTINGS["tokens"].items():
        status, body = request(parts, "/Users?count=0", token)
        if status != 200 or body is None or "totalResults" not in body:
            sys.exit(f"gate: the {name} token did not reach /scim/v2/Users ({status})")

    check_grants(parts, next(iter(SETTINGS["tokens"].values())))
    print("gate: host ready at", parts.geturl(), "with verified TLS and", len(SETTINGS["tokens"]), "tester bindings")


if __name__ == "__main__":
    main()
