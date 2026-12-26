"""Create the throwaway test material of one conformance run in the shared material volume.

The run gets its own CA, TLS certificates, token signing key, database password, host settings and one bearer
token per tester. The CA key and the signing key stay in this container's temporary storage.

Why Python: it combines the certificate functions of the private Docker example with the host settings and needs
only the standard library and the OpenSSL command line.
"""

import json
import os
import secrets
import shutil
import sys
import tempfile
from collections.abc import Sequence
from pathlib import Path

from host_material import (
    FEED,
    MATERIAL,
    create_host_material,
    create_receiver_material,
    open_permissions,
    reset_material,
)
from host_settings import HostClient, HostSettings, grants
from material import Token, sign_token

SERVICE_BASE = "https://scim:8443/scim/v2"
PROFILES = ("standard", "extended", "entra")

# WHY: Okta's test looks users up by email address through GET, which the host accepts only from a client with the
# Okta profile (D-027); the other testers check the behavior without a profile, and with the Entra profile in the
# entra run.
TESTERS = ("scim-validator", "scim2-tester", "scim2-test-suite")
OKTA = HostClient("okta-spec-test", compatibility_profile="Okta")

# WHY: The profile check writes under its own tenant and reads the result under a second one, so its proof does
# not depend on what a tester leaves behind.
CHECKERS = (HostClient("profile-check"), HostClient("profile-check-foreign"))


def profile() -> str:
    """Return the reference host profile of the run, standard, extended or entra."""
    value = os.environ.get("CONFORMANCE_PROFILE") or "standard"
    if value not in PROFILES:
        sys.exit(f"fixture: CONFORMANCE_PROFILE must be one of {', '.join(PROFILES)}, got {value!r}")

    return value


def write_tester_material(testers: Sequence[HostClient], tokens: dict[str, str], nonce: str) -> None:
    """Give each tester the CA certificate, its token and the nonce of the run."""
    for tester in testers:
        folder = MATERIAL / tester.subject
        shutil.copy(MATERIAL / "gate/ca.crt", folder / "ca.crt")
        (folder / "token").write_text(tokens[tester.subject])
        (folder / "run.json").write_text(json.dumps({"nonce": nonce, "subject": tester.subject}))


def write_checker_material(tokens: dict[str, str], nonce: str, selected: str, receiver_token: str) -> None:
    """Give the profile check and the gate their tokens and the values they compare the host with."""
    checkers = {checker.subject: tokens[checker.subject] for checker in CHECKERS}
    shutil.copy(MATERIAL / "gate/ca.crt", MATERIAL / "profile-check/ca.crt")
    (MATERIAL / "profile-check/settings.json").write_text(
        json.dumps({"nonce": nonce, "profile": selected, "tokens": checkers, "receiver": receiver_token, "feed": FEED})
    )

    (MATERIAL / "gate/settings.json").write_text(
        json.dumps({"nonce": nonce, "tokens": tokens, "secrets": [receiver_token], "read": grants(read=True)})
    )


def main() -> None:
    """Replace the material of an earlier run of the same project with fresh material."""
    lifetime = int(os.environ.get("CONFORMANCE_TOKEN_SECONDS", "7200"))
    selected = profile()
    extended = selected == "extended"
    compatibility = "Entra" if selected == "entra" else "Default"
    testers = [*(HostClient(name, compatibility) for name in TESTERS), OKTA]
    clients = [*testers, *CHECKERS]
    reset_material([*(tester.subject for tester in testers), "receiver", "profile-check"])
    with tempfile.TemporaryDirectory(prefix="doka-scim-conformance-") as work:
        certs = Path(work)
        pfx_password = create_host_material(certs)
        receiver = create_receiver_material(certs, 1, SERVICE_BASE, CHECKERS[0].subject)
        tokens = {client.subject: sign_token(certs, Token(client.subject, lifetime)) for client in clients}

    settings = HostSettings(
        pfx_password=pfx_password,
        database_password=secrets.token_hex(32),
        service_base=SERVICE_BASE,
        clients=clients,
        security_events=receiver.security_events if extended else None,
        conformance_types=True if extended else "TestResource",
    )

    settings.write(MATERIAL)
    nonce = secrets.token_hex(16)
    write_tester_material(testers, tokens, nonce)
    entra = [client.subject for client in clients if client.compatibility_profile == "Entra"]
    (MATERIAL / "app/entra-subjects").write_text("".join(subject + "\n" for subject in entra))
    write_checker_material(tokens, nonce, selected, receiver.token)
    open_permissions()
    print(f"conformance material of the {selected} profile created for", ", ".join(tokens))


if __name__ == "__main__":
    main()
