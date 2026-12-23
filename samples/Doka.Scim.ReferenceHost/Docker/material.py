"""Create the TLS certificates, the signing key and the bearer tokens of a private test environment.

The functions write into a material directory with one folder per container: identity for the token issuer, database
for MariaDB, client for the caller and app for the host. Private keys that no container needs stay in a separate
directory for certificates.

Why Python: the scripts that start the containers are Python, and the OpenSSL command line is the only other
requirement.
"""

import base64
import json
import secrets
import shutil
import subprocess
import time
from collections.abc import Sequence
from dataclasses import dataclass
from pathlib import Path

ISSUER = "https://issuer:9443"
AUDIENCE = "doka-scim"
KEY_ID = "docker-fixture"

type Argument = str | Path


@dataclass(frozen=True)
class Token:
    """The claims of a bearer token that differ between callers."""

    subject: str
    lifetime_seconds: int
    audience: str = AUDIENCE


def base64url(data: bytes) -> str:
    """Encode bytes as unpadded base64url, the encoding of JWT segments."""
    return base64.urlsafe_b64encode(data).rstrip(b"=").decode()


def openssl(*args: Argument, data: bytes | None = None) -> bytes:
    """Run openssl quietly, fail on a non-zero exit and return its output."""
    return subprocess.run(["openssl", *map(str, args)], input=data, check=True, capture_output=True).stdout


def create_private_key(path: Path) -> None:
    """Write a new 2048-bit RSA private key."""
    openssl("genpkey", "-algorithm", "RSA", "-pkeyopt", "rsa_keygen_bits:2048", "-out", path)


def create_authority(certs: Path, days: int) -> Path:
    """Create a private CA in the certificate directory and return the path of its certificate."""
    ca = certs / "ca.crt"
    create_private_key(certs / "ca.key")
    openssl(
        *("req", "-x509", "-new", "-sha256", "-days", str(days), "-key", certs / "ca.key", "-out", ca),
        *("-subj", "/CN=SCIM private fixture CA"),
        *("-addext", "basicConstraints=critical,CA:TRUE"),
        *("-addext", "keyUsage=critical,keyCertSign,cRLSign"),
    )

    return ca


def create_server_certificate(certs: Path, host: str, days: int, extra_names: Sequence[str] = ()) -> None:
    """Create the key and the CA-signed server certificate of a host as <host>.key and <host>.crt.

    extra_names adds subject alternative names such as "DNS:localhost".
    """
    key, request, extensions = certs / f"{host}.key", certs / f"{host}.csr", certs / f"{host}.ext"
    create_private_key(key)
    openssl("req", "-new", "-key", key, "-subj", f"/CN={host}", "-out", request)
    extensions.write_text(
        f"subjectAltName={','.join([f'DNS:{host}', *extra_names])}\nbasicConstraints=critical,CA:FALSE\n"
        "keyUsage=digitalSignature,keyEncipherment\nextendedKeyUsage=serverAuth\n"
    )

    openssl(
        *("x509", "-req", "-in", request, "-CA", certs / "ca.crt", "-CAkey", certs / "ca.key"),
        *("-set_serial", str(secrets.randbits(120)), "-days", str(days), "-sha256"),
        *("-extfile", extensions, "-out", certs / f"{host}.crt"),
    )


def create_certificates(certs: Path, days: int = 1, scim_names: Sequence[str] = ()) -> Path:
    """Create a private CA and the certificates of the host, the issuer and the database; return the CA certificate.

    The certificates are valid for the given number of days. scim_names adds subject alternative names to the host
    certificate.
    """
    ca = create_authority(certs, days)
    create_server_certificate(certs, "scim", days, scim_names)
    create_server_certificate(certs, "issuer", days)
    create_server_certificate(certs, "db", days)

    return ca


def create_signing_key(certs: Path, material: Path) -> None:
    """Create the token signing key and publish it as the issuer's JWK set."""
    key = certs / "signing.key"
    create_private_key(key)
    modulus = openssl("rsa", "-in", key, "-noout", "-modulus").decode().strip().split("=")[1]
    jwk = {
        "kty": "RSA",
        "kid": KEY_ID,
        "use": "sig",
        "alg": "RS256",
        "n": base64url(bytes.fromhex(modulus)),
        "e": "AQAB",
    }

    (material / "identity/keys.json").write_text(json.dumps({"keys": [jwk]}))


def distribute_certificates(certs: Path, material: Path) -> None:
    """Copy each certificate and key into the folder of the container that needs it."""
    for file in ("issuer.crt", "issuer.key"):
        shutil.copy(certs / file, material / "identity" / file)

    # WHY: MariaDB runs as its own user inside the container and must be able to read the mounted files.
    for file in ("ca.crt", "db.crt", "db.key"):
        target = material / "database" / file
        shutil.copy(certs / file, target)
        target.chmod(0o644)

    for folder in ("client", "app"):
        shutil.copy(certs / "ca.crt", material / folder / "ca.crt")


def create_server_pfx(certs: Path, material: Path) -> str:
    """Bundle the host certificate as a PKCS #12 file and return its random password."""
    password = secrets.token_hex(24)
    openssl(
        *("pkcs12", "-export", "-out", material / "app/server.pfx"),
        *("-inkey", certs / "scim.key", "-in", certs / "scim.crt", "-passout", "stdin"),
        data=f"{password}\n".encode(),
    )

    return password


def sign_token(certs: Path, token: Token) -> str:
    """Return a signed RS256 JWT of the test issuer."""
    now = int(time.time())
    header = {"alg": "RS256", "kid": KEY_ID}
    claims = {
        "sub": token.subject,
        "iss": ISSUER,
        "aud": token.audience,
        "iat": now,
        "nbf": now - 5,
        "exp": now + token.lifetime_seconds,
    }

    unsigned = ".".join(base64url(json.dumps(part).encode()) for part in (header, claims))
    signature = openssl("dgst", "-sha256", "-sign", certs / "signing.key", data=unsigned.encode())

    return f"{unsigned}.{base64url(signature)}"
