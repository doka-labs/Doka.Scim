"""Create the certificates, tokens and settings that the containers of the example mount.

Each container gets its own folder: tls keeps the private keys no container needs, identity belongs to the issuer,
database and init to MariaDB, client to the probe and app to the host.

Why Python: it prepares the containers from outside the .NET build and needs only the standard library and the
OpenSSL command line.
"""

import hashlib
import json
import secrets
from pathlib import Path

import material
from client_grants import CLIENTS

TOKEN_LIFETIME_SECONDS = 600


def write_probe_policy(certs: Path, directory: Path) -> None:
    """Write the certificate pin and one bearer token per client; the subject "invalid" gets a wrong audience."""
    # WHY: The probe pins the host certificate instead of trusting the CA alone.
    certificate = material.openssl("x509", "-in", certs / "scim.crt", "-outform", "DER")
    policy = {"pin": hashlib.sha256(certificate).hexdigest()}
    for client in CLIENTS:
        policy[client.subject] = material.sign_token(certs, material.Token(client.subject, TOKEN_LIFETIME_SECONDS))

    invalid = material.Token("invalid", TOKEN_LIFETIME_SECONDS, audience="wrong")
    policy[invalid.subject] = material.sign_token(certs, invalid)
    (directory / "client/settings.json").write_text(json.dumps(policy))


def write_host_settings(directory: Path, pfx_password: str) -> None:
    """Write the host settings and the MariaDB environment with a fresh database password."""
    password = secrets.token_hex(32)
    certificate = {"Path": "/app/server.pfx", "Password": pfx_password}
    settings = {
        "Logging": {"LogLevel": {"Default": "Warning"}},
        "ConnectionStrings": {
            "Scim": f"Server=db;Database=scim;User ID=fixture;Password={password};SslMode=VerifyFull;SslCa=/app/ca.crt"
        },
        "Authentication": {"Authority": material.ISSUER, "Audience": material.AUDIENCE},
        "Scim": {
            "ServiceBase": "https://scim:8443/scim/v2",
            "Clients": [client.to_settings() for client in CLIENTS],
        },
        "Kestrel": {"Endpoints": {"Https": {"Url": "https://0.0.0.0:8443", "Certificate": certificate}}},
    }

    (directory / "app/appsettings.json").write_text(json.dumps(settings))
    (directory / "db.env").write_text(
        f"MARIADB_DATABASE=scim\nMARIADB_USER=fixture\nMARIADB_PASSWORD={password}\nMARIADB_RANDOM_ROOT_PASSWORD=1\n"
    )


def create_fixture(directory: Path) -> None:
    """Create every certificate, key, token and setting the containers mount from the directory."""
    for name in ("tls", "identity", "client", "database", "init", "app"):
        (directory / name).mkdir()

    certs = directory / "tls"
    material.create_certificates(certs)
    material.create_signing_key(certs, directory)
    material.distribute_certificates(certs, directory)
    pfx_password = material.create_server_pfx(certs, directory)
    write_probe_policy(certs, directory)
    write_host_settings(directory, pfx_password)
