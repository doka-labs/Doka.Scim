"""Prepare the playground's certificates, host settings and a fresh test token.

The first start creates a private CA, the TLS certificates of the host, the issuer and the database, the token
signing key and the database password in the material volume. Later starts keep them, so the CA a tester trusts
and the database stay valid until "docker compose down --volumes". Every start writes the host settings for the
published port and issues a new bearer token. The CA, the token, the base URL and a summary go to the output
folder that the compose file mounts from the sample directory.

Why Python: the material helpers of docker/conformance/fixture.py and of the private Docker example are reused
as they are; the rest needs only the standard library and the OpenSSL command line.
"""

import json
import os
import shutil
import secrets
import sys
from pathlib import Path

# WHY: The conformance fixture is mounted next to this script and is not a package.
sys.path.insert(0, "/conformance")

import fixture

MATERIAL = fixture.MATERIAL
AUTHORITY = MATERIAL / "authority"
OUTPUT = Path("/output")
SUBJECT = "playground"


def create_material():
    """Create the CA, the certificates, the signing key and the passwords of a new playground."""
    fixture.reset_material(["authority"])
    days = int(os.environ.get("PLAYGROUND_CERTIFICATE_DAYS", "90"))
    _, jwk, pfx = fixture.create_host_material(AUTHORITY, days, ["DNS:localhost", "IP:127.0.0.1"])
    (AUTHORITY / "pfx-password").write_text(pfx)
    (AUTHORITY / "jwk.json").write_text(json.dumps(jwk))
    (MATERIAL / "database/password").write_text(secrets.token_hex(32))


def main():
    """Create the material on the first start, then write the settings, the token and the output files."""
    port = int(os.environ.get("PLAYGROUND_PORT", "8443"))
    lifetime = int(os.environ.get("PLAYGROUND_TOKEN_HOURS", "12")) * 3600
    base_url = f"https://localhost:{port}/scim/v2"
    if not (AUTHORITY / "jwk.json").is_file():
        create_material()
        print("playground: created a new CA, certificates, signing key and database password")

    fixture.write_settings(
        (AUTHORITY / "pfx-password").read_text(),
        (MATERIAL / "database/password").read_text(),
        service_base=base_url,
        subjects=[SUBJECT],
        search_rate=fixture.SEARCH_RATE)

    token = fixture.sign_token(AUTHORITY, json.loads((AUTHORITY / "jwk.json").read_text()), SUBJECT, lifetime)
    (MATERIAL / "gate/settings.json").write_text(
        json.dumps({"tokens": {SUBJECT: token}, "read": fixture.grants(read=True)}))

    # WHY: The CA key and the signing key stay readable for this container only.
    fixture.open_permissions()
    for path in AUTHORITY.iterdir():
        if path.suffix == ".key":
            path.chmod(0o600)

    for entry in OUTPUT.iterdir():
        if entry.is_file() and entry.name != ".gitignore":
            entry.unlink()

    shutil.copy(AUTHORITY / "ca.crt", OUTPUT / "ca.crt")
    (OUTPUT / "token").write_text(token)
    (OUTPUT / "scim.env").write_text(f"SCIM_BASE_URL={base_url}\nSCIM_AUTH_TOKEN={token}\n")
    (OUTPUT / "ready.txt").write_text(
        "Doka.Scim playground is ready (demo with synthetic data, not for production).\n"
        f"  SCIM base URL: {base_url}\n"
        f"  Bearer token:  {token}\n"
        f"  Token valid for {lifetime // 3600} hours; restart the playground for a new one.\n"
        "  CA certificate, token and both values as environment variables: the output folder of the sample\n"
        "  (ca.crt, token, scim.env).\n")

    print("playground: settings and a new token written for", base_url)


if __name__ == "__main__":
    main()
