"""Prepare the playground's certificates, host settings and a fresh test token.

The first start creates a private CA, the TLS certificates of the host, the issuer and the database, the token
signing key and the database password in the material volume. Later starts keep them, so the CA a tester trusts
and the database stay valid until "docker compose down --volumes". Every start writes the host settings for the
published port and issues a new bearer token. The CA, the token, the base URL and a summary go to the output
folder that the compose file mounts from the sample directory. With PLAYGROUND_PROFILE=extended the host also
accepts asynchronous requests and pushes the security events of the playground client to the receiver, which
appends them to output/events.jsonl.

Why Python: it uses the material and settings modules of docker/conformance; the rest needs only the standard library
and the OpenSSL command line.
"""

import json
import os
import secrets
import shutil
import sys
from dataclasses import dataclass
from pathlib import Path

from host_material import MATERIAL, create_host_material, create_receiver_material, open_permissions, reset_material
from host_settings import HostClient, HostSettings, JsonObject, grants
from material import Token, sign_token

AUTHORITY = MATERIAL / "authority"
OUTPUT = Path("/output")
SUBJECT = "playground"
PROFILES = ("standard", "extended")
PFX_PASSWORD = AUTHORITY / "pfx-password"
DATABASE_PASSWORD = MATERIAL / "database/password"
EVENTS = AUTHORITY / "security-events.json"


@dataclass(frozen=True)
class Options:
    """The PLAYGROUND_ variables of this start."""

    port: int
    token_hours: int
    certificate_days: int
    extended: bool

    @property
    def base_url(self) -> str:
        """The SCIM base URL on the published port."""
        return f"https://localhost:{self.port}/scim/v2"


def read_options() -> Options:
    """Read the options; an unknown profile stops the script."""
    profile = os.environ.get("PLAYGROUND_PROFILE") or "standard"
    if profile not in PROFILES:
        sys.exit(f"playground: PLAYGROUND_PROFILE must be standard or extended, got {profile!r}")

    return Options(
        port=int(os.environ.get("PLAYGROUND_PORT", "8443")),
        token_hours=int(os.environ.get("PLAYGROUND_TOKEN_HOURS", "12")),
        certificate_days=int(os.environ.get("PLAYGROUND_CERTIFICATE_DAYS", "90")),
        extended=profile == "extended",
    )


def create_material(days: int) -> None:
    """Create the CA, the certificates, the signing key and the passwords of a new playground."""
    reset_material(["authority"])
    pfx_password = create_host_material(AUTHORITY, days, ["DNS:localhost", "IP:127.0.0.1"])
    DATABASE_PASSWORD.write_text(secrets.token_hex(32))

    # WHY: The file marks complete material, so it is written last; an interrupted first start begins again.
    PFX_PASSWORD.write_text(pfx_password)


def security_events(options: Options) -> JsonObject:
    """Return the Scim:SecurityEvents section; create the receiver material once.

    A playground created before the extended mode existed gets the receiver material on its next start.
    """
    if not EVENTS.is_file():
        created = create_receiver_material(AUTHORITY, options.certificate_days, options.base_url, SUBJECT)
        EVENTS.write_text(json.dumps(created.security_events))

    # WHY: The SET issuer is the host's base URL, which follows the published port of this start.
    receiver = MATERIAL / "receiver/receiver.json"
    receiver.write_text(json.dumps({**json.loads(receiver.read_text()), "issuer": options.base_url}))

    return json.loads(EVENTS.read_text())


def protect_material() -> None:
    """Make the material readable for the services, but keep the CA key and the signing key for this container."""
    open_permissions()
    for key in AUTHORITY.glob("*.key"):
        key.chmod(0o600)


def write_output(options: Options, token: str) -> None:
    """Replace the files of the output folder with the CA, the token and the summary of this start."""
    for entry in OUTPUT.iterdir():
        if entry.is_file() and entry.name != ".gitignore":
            entry.unlink()

    shutil.copy(AUTHORITY / "ca.crt", OUTPUT / "ca.crt")
    (OUTPUT / "token").write_text(token)
    (OUTPUT / "scim.env").write_text(f"SCIM_BASE_URL={options.base_url}\nSCIM_AUTH_TOKEN={token}\n")
    lines = [
        "Doka.Scim playground is ready (demo with synthetic data, not for production).",
        f"  SCIM base URL: {options.base_url}",
        f"  Bearer token:  {token}",
        f"  Token valid for {options.token_hours} hours; restart the playground for a new one.",
        "  CA certificate, token and both values as environment variables: the output folder of the sample",
        "  (ca.crt, token, scim.env).",
    ]

    if options.extended:
        lines += [
            "  Extended mode: asynchronous requests (Prefer: respond-async) and security events; the SETs the",
            "  receiver acknowledged are appended to output/events.jsonl.",
        ]

    (OUTPUT / "ready.txt").write_text("\n".join(lines) + "\n")


def main() -> None:
    """Create the material on the first start, then write the settings, the token and the output files."""
    options = read_options()
    if not PFX_PASSWORD.is_file():
        create_material(options.certificate_days)
        print("playground: created a new CA, certificates, signing key and database password")

    events = security_events(options)
    settings = HostSettings(
        pfx_password=PFX_PASSWORD.read_text(),
        database_password=DATABASE_PASSWORD.read_text(),
        service_base=options.base_url,
        clients=[HostClient(SUBJECT)],
        security_events=events if options.extended else None,
    )

    settings.write(MATERIAL)
    token = sign_token(AUTHORITY, Token(SUBJECT, options.token_hours * 3600))
    (MATERIAL / "gate/settings.json").write_text(json.dumps({"tokens": {SUBJECT: token}, "read": grants(read=True)}))
    protect_material()
    write_output(options, token)
    profile = "extended" if options.extended else "standard"
    print(f"playground: settings ({profile} profile) and a new token written for", options.base_url)


if __name__ == "__main__":
    main()
