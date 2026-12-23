"""Exercise the reference host as a SCIM client inside the private network of the Docker example.

Usage: python probe.py [before-activation | exercise | remove-password | replay-password-removal]

Why Python: the probe acts as a SCIM client that is not built on .NET, which shows that the reference host works with
an independent client; it needs only the standard library.
"""

import argparse
import ssl
import time
from pathlib import Path

from probe_bulk import check_bulk
from probe_client import ENABLED, OKTA, ScimClient, read_policy
from probe_discovery import check_discovery, check_schema_discovery
from probe_extensions import check_custom_extension, check_tenant_isolation
from probe_groups import check_bound_group_changes, check_default_member_removal
from probe_messages import USER, JsonObject
from probe_passwords import (
    check_okta_password_profile,
    check_password_assignment,
    read_removal,
    remove_password,
    replay_password_removal,
)
from probe_users import check_okta_full_put, check_sensitive_filter, replay_entra_user, replay_okta_user

FILES = Path("/client")


def create_client() -> ScimClient:
    """Create the client from the mounted CA certificate, pin and tokens."""
    context = ssl.create_default_context(cafile=FILES / "ca.crt")
    context.minimum_version = ssl.TLSVersion.TLSv1_2

    return ScimClient(read_policy(FILES / "settings.json"), context)


def wait_for_host(client: ScimClient) -> JsonObject:
    """Wait until the reference host answers discovery and return its public ServiceProviderConfig."""
    # WHY: The host container starts in parallel with the probe. The wait has no time limit, so a slow machine does
    # not fail the run; the wait ends when the containers are removed.
    while True:
        try:
            return client.get("/ServiceProviderConfig", None, 200)
        except OSError:
            time.sleep(1)


def check_before_activation(client: ScimClient) -> None:
    """Check that the configured Entra binding is refused with 503 before its activation."""
    client.get("/Users?startIndex=1", ENABLED, 503)
    assert client.get("/Users?startIndex=1", OKTA, 200)["totalResults"] == 0
    client.post("/Users", ENABLED, {"schemas": [USER], "userName": "preactivation"}, 503)
    print("configured Entra binding: 503 before authorized activation", flush=True)


def exercise(client: ScimClient, public_config: JsonObject) -> None:
    """Run every check of the reference host after the activation."""
    check_discovery(client, public_config)
    check_schema_discovery(client)
    check_sensitive_filter(client)
    entra_id = replay_entra_user(client)
    okta_id = replay_okta_user(client)
    check_okta_full_put(client, okta_id)
    check_okta_password_profile(client)
    check_default_member_removal(client, entra_id)
    check_bound_group_changes(client)
    custom_user = check_custom_extension(client)
    check_tenant_isolation(client, custom_user)
    person_id = check_bulk(client)
    check_password_assignment(client, okta_id, person_id)


def main() -> None:
    """Wait for the host and run the scenario that the command line selects, by default every check."""
    scenarios = ("before-activation", "exercise", "remove-password", "replay-password-removal")
    parser = argparse.ArgumentParser(description="Exercise the reference host as a SCIM client.")
    parser.add_argument("scenario", nargs="?", choices=scenarios, default="exercise")
    scenario: str = parser.parse_args().scenario
    client = create_client()
    public_config = wait_for_host(client)
    match scenario:
        case "before-activation":
            check_before_activation(client)
        case "remove-password":
            remove_password(client)
        case "replay-password-removal":
            replay_password_removal(client, read_removal(FILES / "replay.json"))
        case _:
            exercise(client, public_config)


if __name__ == "__main__":
    main()
