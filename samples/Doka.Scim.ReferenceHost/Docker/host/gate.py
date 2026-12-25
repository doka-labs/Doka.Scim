"""Check that the reference host is ready and reached as intended before anything else uses it.

The gate waits for the host, verifies its certificate chain and service name, rejects an anonymous request and
proves that every token of the material reaches /scim/v2 under its own binding. It also compares the attributes the host
serves in /Schemas with the field grants of the material, so a drifted grant list fails here and not as a
flood of authorization failures in a tester.

Why Python: an independent client that is not built on .NET; it needs only the standard library.
"""

import http.client
import json
import socket
import ssl
import sys
import time
from collections.abc import Iterator
from pathlib import Path
from typing import NotRequired, TypedDict

from scim_client import HttpsClient, Response, host_address, host_client

MATERIAL = Path("/gate")
BASE = "/scim/v2"
RESOURCE_SCHEMAS = {
    "urn:ietf:params:scim:schemas:core:2.0:User",
    "urn:ietf:params:scim:schemas:core:2.0:Group",
    "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User",
    "urn:example:scim:schemas:extension:assignment:2.0:User",
}

# WHY: The core schemas list the common attributes id and meta (RFC 7643 section 3.1). The provider assigns them
# and returns them to every reader of the resource, so they need no field grant.
COMMON_UNGRANTED = {"id", "meta"}


class GateSettings(TypedDict):
    """The part of gate/settings.json this script reads: a token per client and the granted fields."""

    tokens: dict[str, str]
    read: list[str]


class Attribute(TypedDict):
    """An attribute definition of a SCIM schema resource."""

    name: str
    subAttributes: NotRequired[list["Attribute"]]


class Schema(TypedDict):
    """A SCIM schema resource."""

    id: str
    attributes: NotRequired[list[Attribute]]


def accepts_wrong_name(host: HttpsClient) -> bool:
    """Return whether a TLS handshake with the host succeeds while expecting another service name."""
    with socket.create_connection((host.host, host.port)) as sock:
        try:
            with host.context.wrap_socket(sock, server_hostname="not-the-scim-host"):
                return True
        except ssl.SSLCertVerificationError:
            return False


def wait_for_host(host: HttpsClient) -> None:
    """Wait until the host answers the public configuration; fail if its container stops first."""
    # WHY: The wait has no time limit, so a slow machine does not fail the run. The host container has started before
    # the gate, and the network knows its name only while it runs.
    reported = ""
    while True:
        try:
            status = host.get(BASE + "/ServiceProviderConfig").status
            if status == 200:
                return

            failure = f"status {status}"
        except ssl.SSLCertVerificationError as error:
            sys.exit(f"gate: the host certificate does not verify against the run's CA: {error}")
        except socket.gaierror:
            sys.exit("gate: the host container stopped before the host was ready")
        except (OSError, http.client.HTTPException) as error:
            failure = type(error).__name__

        if failure != reported:
            print(f"gate: waiting for the host ({failure})", flush=True)
            reported = failure

        time.sleep(2)


def is_list_response(response: Response) -> bool:
    """Return whether the answer is a successful SCIM list."""
    if response.status != 200:
        return False

    try:
        return "totalResults" in json.loads(response.body)
    except ValueError:
        return False


def attribute_paths(schema: Schema) -> Iterator[str]:
    """Yield every attribute and sub-attribute path of a schema resource that a field grant decides."""
    for attribute in schema.get("attributes", []):
        if attribute["name"] in COMMON_UNGRANTED:
            continue

        yield attribute["name"]
        for sub in attribute.get("subAttributes", []):
            yield attribute["name"] + "." + sub["name"]


def check_grants(host: HttpsClient, token: str, granted: set[str]) -> None:
    """Fail when the host serves a resource attribute that the material does not grant."""
    response = host.get(BASE + "/Schemas", token)
    if response.status != 200:
        sys.exit(f"gate: /Schemas returned {response.status} for a tester token")

    schemas: list[Schema] = json.loads(response.body).get("Resources", [])
    served = [schema for schema in schemas if schema.get("id") in RESOURCE_SCHEMAS]
    if {schema["id"] for schema in served} != RESOURCE_SCHEMAS:
        sys.exit("gate: /Schemas does not list the expected resource schemas")

    paths = [f"{schema['id']}:{path}" for schema in served for path in attribute_paths(schema)]
    missing = sorted(path for path in paths if path.lower() not in granted)
    if missing:
        sys.exit("gate: the material grants do not cover these served attributes: " + ", ".join(missing))


def main() -> None:
    """Run the readiness, transport, authentication and binding checks."""
    settings: GateSettings = json.loads((MATERIAL / "settings.json").read_text())
    tokens = settings["tokens"]
    address = host_address("gate")
    host = host_client(address, MATERIAL / "ca.crt")
    wait_for_host(host)
    if accepts_wrong_name(host):
        sys.exit("gate: a TLS handshake under a wrong service name was accepted")

    status = host.get(BASE + "/Users?count=0").status
    if status != 401:
        sys.exit(f"gate: an anonymous user search returned {status} instead of 401")

    for name, token in tokens.items():
        response = host.get(BASE + "/Users?count=0", token)
        if not is_list_response(response):
            sys.exit(f"gate: the {name} token did not reach /scim/v2/Users ({response.status})")

    check_grants(host, next(iter(tokens.values())), {field.lower() for field in settings["read"]})
    print("gate: host ready at", address.geturl(), "with verified TLS and", len(tokens), "tester bindings")


if __name__ == "__main__":
    main()
