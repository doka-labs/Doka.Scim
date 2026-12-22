"""Create the throwaway test material of one conformance run in the shared material volume.

The run gets its own CA, TLS certificates, token signing key, database password, host settings and one bearer
token per tester. Each service mounts only its own directory of the volume, so private keys reach only the
service that presents them. The CA key and the signing key stay in this container's temporary storage.

Why Python: the certificate helpers of the private Docker example (samples/Doka.Scim.ReferenceHost/Docker/run.py)
are reused as they are, and the rest needs only the standard library and the OpenSSL command line.
"""

import json
import os
import secrets
import shutil
import sys
import tempfile
import time
from pathlib import Path

# WHY: The example's helpers are imported from the mounted example directory, which is not a package.
sys.path.insert(0, "/repository/samples/Doka.Scim.ReferenceHost/Docker")

import run as example

MATERIAL = Path("/material")
USER = "urn:ietf:params:scim:schemas:core:2.0:User"
GROUP = "urn:ietf:params:scim:schemas:core:2.0:Group"
ENTERPRISE = "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User"
ASSIGNMENT = "urn:example:scim:schemas:extension:assignment:2.0:User"
TESTERS = ["scim-validator", "scim2-tester", "scim2-test-suite"]

# WHY: The provider's default search budget (10 requests, 5 more per second) answers the bursts of a tester with
# 429, which turns a run's counts into a matter of timing. These budgets admit 1000 searches per second for each
# client and for the installation.
SEARCH_RATE = {
    "Client": {"Capacity": 1000, "Replenishment": 1000, "Period": "00:00:01"},
    "Aggregate": {"Capacity": 1000, "Replenishment": 1000, "Period": "00:00:01"},
}

# WHY: The host grants every field explicitly. These lists name every attribute and sub-attribute of the
# reference host's resource types (ScimIdentitySchemas plus the Assignment extension), so a tester sees the
# full profile instead of a fixture's narrow grant. The gate compares them with the served /Schemas.
MULTI = ["value", "display", "type", "primary"]
USER_FIELDS = [
    "externalId",
    "userName",
    "name",
    *("name." + part for part in ["formatted", "familyName", "givenName", "middleName", "honorificPrefix",
                                  "honorificSuffix"]),
    "displayName",
    "nickName",
    "profileUrl",
    "title",
    "userType",
    "preferredLanguage",
    "locale",
    "timezone",
    "active",
    "password",
    *(name + suffix for name in ["emails", "phoneNumbers", "ims", "photos", "entitlements", "roles",
                                 "x509Certificates"] for suffix in ["", *("." + part for part in MULTI)]),
    "addresses",
    *("addresses." + part for part in ["formatted", "streetAddress", "locality", "region", "postalCode", "country",
                                       "type", "primary"]),
]

USER_READ_ONLY = ["groups", "groups.value", "groups.$ref", "groups.display", "groups.type"]
ENTERPRISE_FIELDS = ["employeeNumber", "costCenter", "organization", "division", "department", "manager",
                     "manager.value", "manager.$ref"]

ENTERPRISE_READ_ONLY = ["manager.displayName"]
GROUP_FIELDS = ["externalId", "displayName", "members", "members.value", "members.$ref", "members.type",
                "members.display"]

ASSIGNMENT_FIELDS = ["level", "office"]


def grants(read):
    """Return the schema-qualified field grants for reading or writing."""
    fields = [USER + ":" + path for path in USER_FIELDS + (USER_READ_ONLY if read else [])]
    fields += [ENTERPRISE + ":" + path for path in ENTERPRISE_FIELDS + (ENTERPRISE_READ_ONLY if read else [])]
    fields += [ASSIGNMENT + ":" + path for path in ASSIGNMENT_FIELDS]
    fields += [GROUP + ":" + path for path in GROUP_FIELDS]

    return fields


def client(subject):
    """Return a client binding with its own tenant and source, every operation and every field."""

    return {
        "Subject": subject,
        "Tenant": subject,
        "Source": subject,
        "Operations": ["Read", "Search", "Create", "Replace", "Patch", "Delete"],
        "Read": grants(read=True),
        "Write": grants(read=False),
    }


def sign_token(certs, jwk, subject, lifetime):
    """Return a signed RS256 JWT for the subject that stays valid for the whole run."""
    now = int(time.time())
    claims = {
        "sub": subject,
        "iss": "https://issuer:9443",
        "aud": "doka-scim",
        "iat": now,
        "nbf": now - 5,
        "exp": now + lifetime,
    }

    header = {"alg": "RS256", "kid": jwk["kid"]}
    unsigned = ".".join(example.b64(json.dumps(part).encode()) for part in [header, claims])
    signature = example.openssl("dgst", "-sha256", "-sign", certs / "signing.key", data=unsigned.encode())

    return unsigned + "." + example.b64(signature)


def write_settings(pfx, password, service_base="https://scim:8443/scim/v2", subjects=TESTERS, search_rate=None):
    """Write the host settings with one client binding per subject and the database password file.

    search_rate becomes the host's Scim:SearchRate section; without it the host keeps the default budgets.
    """
    settings = {
        "Logging": {"LogLevel": {"Default": "Warning"}},
        "ConnectionStrings": {
            "Scim": f"Server=db;Database=scim;User ID=fixture;Password={password};SslMode=VerifyFull;"
                    "SslCa=/config/ca.crt"
        },
        "Authentication": {"Authority": "https://issuer:9443", "Audience": "doka-scim"},
        "Scim": {"ServiceBase": service_base, "Clients": [client(name) for name in subjects]},
        "Kestrel": {
            "Endpoints": {
                "Https": {"Url": "https://0.0.0.0:8443", "Certificate": {"Path": "/config/server.pfx",
                                                                         "Password": pfx}}
            }
        },
    }

    if search_rate:
        settings["Scim"]["SearchRate"] = search_rate

    (MATERIAL / "app/appsettings.json").write_text(json.dumps(settings))
    (MATERIAL / "database/password").write_text(password)
    (MATERIAL / "database/password").chmod(0o644)


def reset_material(names):
    """Empty the material volume and create the directories run.py's helpers and the services use."""
    for entry in MATERIAL.iterdir():
        shutil.rmtree(entry) if entry.is_dir() else entry.unlink()

    for name in ["identity", "database", "client", "app", "gate", *names]:
        (MATERIAL / name).mkdir()


def create_host_material(certs, days=1, scim_names=()):
    """Create the CA, the certificates, the signing key and the host's PKCS #12 file; return CA, JWK and password.

    The CA key and the signing key stay in certs. The gate gets its copy of the CA.
    """
    ca = example.create_certificates(certs, days, scim_names)
    jwk = example.create_signing_key(certs, MATERIAL)
    example.distribute_certificates(certs, ca, MATERIAL)
    pfx = example.create_server_pfx(certs, MATERIAL)

    # WHY: run.py puts the CA into client/, which these runs do not use; each consumer gets its own copy.
    shutil.rmtree(MATERIAL / "client")
    shutil.copy(ca, MATERIAL / "gate/ca.crt")

    return ca, jwk, pfx


def open_permissions():
    """Make the material readable for the services, which run as their own users (app, mysql).

    OpenSSL writes PKCS #12 files for the owner only.
    """
    for path in MATERIAL.rglob("*"):
        path.chmod(0o755 if path.is_dir() else 0o644)


def main():
    """Replace the material of an earlier run of the same project with fresh material."""
    lifetime = int(os.environ.get("CONFORMANCE_TOKEN_SECONDS", "7200"))
    reset_material(TESTERS)
    with tempfile.TemporaryDirectory(prefix="doka-scim-conformance-") as work:
        certs = Path(work)
        ca, jwk, pfx = create_host_material(certs)
        write_settings(pfx, secrets.token_hex(32), search_rate=SEARCH_RATE)
        nonce = secrets.token_hex(16)
        tokens = {}
        for name in TESTERS:
            tokens[name] = sign_token(certs, jwk, name, lifetime)
            shutil.copy(ca, MATERIAL / name / "ca.crt")
            (MATERIAL / name / "token").write_text(tokens[name])
            (MATERIAL / name / "run.json").write_text(json.dumps({"nonce": nonce, "subject": name}))

        (MATERIAL / "gate/settings.json").write_text(
            json.dumps({"nonce": nonce, "tokens": tokens, "read": grants(read=True)}))

    open_permissions()
    print("conformance material created for", ", ".join(TESTERS))


if __name__ == "__main__":
    main()
