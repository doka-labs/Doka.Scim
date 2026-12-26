"""Create the material volume of the containerized reference host: certificates, keys and the receiver's secrets.

Each service mounts only its own directory of the volume, so private keys reach only the service that presents
them.

Why Python: the certificate functions of the reference host's private Docker example are Python, and the rest needs
only the standard library and the OpenSSL command line.
"""

import json
import secrets
import shutil
from collections.abc import Iterable, Sequence
from dataclasses import dataclass
from pathlib import Path

import material
from host_settings import JsonObject

MATERIAL = Path("/material")
FEED = "profile-check-events"
RECEIVER = "https://receiver:9443/events"


@dataclass(frozen=True)
class Receiver:
    """The receiver's bearer token and the Scim:SecurityEvents section that pushes to it."""

    token: str
    security_events: JsonObject


def reset_material(names: Iterable[str]) -> None:
    """Empty the material volume and create the directories of the services and the given ones."""
    for entry in MATERIAL.iterdir():
        if entry.is_dir():
            shutil.rmtree(entry)
        else:
            entry.unlink()

    for name in ["identity", "database", "client", "app", "gate", *names]:
        (MATERIAL / name).mkdir()


def create_host_material(certs: Path, days: int = 1, scim_names: Sequence[str] = ()) -> str:
    """Create the CA, the certificates, the signing key and the host's PKCS #12 file; return its password.

    The CA key and the signing key stay in certs. The gate gets its copy of the CA certificate.
    """
    ca = material.create_certificates(certs, days, scim_names)
    material.create_signing_key(certs, MATERIAL)
    material.distribute_certificates(certs, MATERIAL)
    pfx_password = material.create_server_pfx(certs, MATERIAL)

    # WHY: The client directory belongs to the private Docker example; here each consumer gets its own copy of the CA.
    shutil.rmtree(MATERIAL / "client")
    shutil.copy(ca, MATERIAL / "gate/ca.crt")

    return pfx_password


def create_receiver_material(certs: Path, days: int, service_base: str, client: str) -> Receiver:
    """Create the receiver's certificate, the host's SET signing key and the feed token.

    The receiver gets its certificate, the public SET key and its settings; the host gets the private SET key in
    app. The returned section accepts asynchronous requests in request mode and binds one feed to the channel of the
    client.
    """
    receiver = MATERIAL / "receiver"
    receiver.mkdir(exist_ok=True)
    material.create_server_certificate(certs, "receiver", days)
    for file in ("receiver.crt", "receiver.key"):
        shutil.copy(certs / file, receiver / file)

    signing_key = MATERIAL / "app/set-signing.pem"
    material.openssl("genpkey", "-algorithm", "EC", "-pkeyopt", "ec_paramgen_curve:P-256", "-out", signing_key)
    material.openssl("pkey", "-in", signing_key, "-pubout", "-out", receiver / "set-signing.pub.pem")
    token = secrets.token_hex(32)
    (receiver / "receiver.json").write_text(json.dumps({"token": token, "issuer": service_base, "audience": RECEIVER}))
    feed = {"Id": FEED, "Client": client, "Endpoint": RECEIVER, "Audience": RECEIVER, "Token": token}

    return Receiver(token, {"SigningKey": "/config/set-signing.pem", "AsyncRequest": "request", "Feeds": [feed]})


def open_permissions() -> None:
    """Make the material readable for the services, which run as their own users."""
    # WHY: OpenSSL writes PKCS #12 files for the owner only, and the host and the database use other users.
    for path in MATERIAL.rglob("*"):
        path.chmod(0o755 if path.is_dir() else 0o644)
