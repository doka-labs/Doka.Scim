"""Start the real reference host, MariaDB and a test issuer in an isolated Docker network.

Usage: python3 run.py

The script creates throwaway certificates, signing keys and client tokens, publishes the reference host, starts
MariaDB, the test issuer and the host in an internal Docker network, runs the probe against them and checks the
stored state in MariaDB. Every container and the network are removed at the end.

Why Python: it orchestrates Docker, certificates and the probe from outside the .NET build and needs only the
standard library.
"""

import base64
import hashlib
import json
import os
import secrets
import shutil
import subprocess
import tempfile
import time
from pathlib import Path

HERE = Path(__file__).resolve().parent
PROJECT = HERE.parent
ROOT = PROJECT.parents[1]

# WHY: Images are pinned by digest, so a run never pulls a changed image under the same tag.
DB = "mariadb@sha256:7a6c5d2070f93bb2b233ca818e46dc5ae2f25dd655f794e5216e36dba2d114a3"
DOTNET = "mcr.microsoft.com/dotnet/sdk@sha256:aff8e56307cc2389d1b07d60a2d9512402361d445be6e24630e1edf89ae50bcd"
PYTHON = "python@sha256:9ef1a599f863231c3d91e941389bfdc4a2d6070557243d54df1a4e57015b960e"
USER = "urn:ietf:params:scim:schemas:core:2.0:User:"
GROUP = "urn:ietf:params:scim:schemas:core:2.0:Group:"
ASSIGNMENT = "urn:example:scim:schemas:extension:assignment:2.0:User:"
SUBJECTS = ["entra", "okta", "okta-password", "entra-profile", "other-tenant", "invalid"]


def command(*args, data=None, quiet=False):
    """Run a command in the repository root, fail on a non-zero exit and return its output when quiet."""

    return subprocess.run(
        list(map(str, args)),
        input=data,
        check=True,
        stdout=subprocess.PIPE if quiet else None,
        stderr=subprocess.PIPE if quiet else None,
        cwd=ROOT,
    ).stdout


def b64(data):
    """Encode bytes as unpadded base64url, the encoding of JWT segments."""
    return base64.urlsafe_b64encode(data).rstrip(b"=").decode()


def openssl(*args, data=None):
    """Run openssl quietly and return its output."""
    return command("openssl", *args, data=data, quiet=True)


def key(path):
    """Write a new 2048-bit RSA private key."""
    openssl("genpkey", "-algorithm", "RSA", "-pkeyopt", "rsa_keygen_bits:2048", "-out", path)


def create_certificates(certs, days=1, scim_names=()):
    """Create a private CA and server certificates for the host, the issuer and the database.

    The certificates are valid for the given number of days. scim_names adds subject alternative names such as
    "DNS:localhost" to the host certificate.
    """
    ca = certs / "ca.crt"
    key(certs / "ca.key")
    openssl(
        "req",
        "-x509",
        "-new",
        "-sha256",
        "-days",
        str(days),
        "-key",
        certs / "ca.key",
        "-out",
        ca,
        "-subj",
        "/CN=SCIM private fixture CA",
        "-addext",
        "basicConstraints=critical,CA:TRUE",
        "-addext",
        "keyUsage=critical,keyCertSign,cRLSign",
    )

    for host in ["scim", "issuer", "db"]:
        key(certs / (host + ".key"))
        openssl("req", "-new", "-key", certs / (host + ".key"), "-subj", "/CN=" + host, "-out", certs / (host + ".csr"))
        ext = certs / "leaf.ext"
        names = ",".join(["DNS:" + host, *(scim_names if host == "scim" else [])])
        ext.write_text(
            f"subjectAltName={names}\nbasicConstraints=critical,CA:FALSE\n"
            "keyUsage=digitalSignature,keyEncipherment\nextendedKeyUsage=serverAuth\n"
        )

        openssl(
            "x509",
            "-req",
            "-in",
            certs / (host + ".csr"),
            "-CA",
            ca,
            "-CAkey",
            certs / "ca.key",
            "-set_serial",
            str(secrets.randbits(120)),
            "-days",
            str(days),
            "-sha256",
            "-extfile",
            ext,
            "-out",
            certs / (host + ".crt"),
        )

    return ca


def create_signing_key(certs, tmp):
    """Create the token signing key, publish it as the issuer's JWK set and return the JWK."""
    key(certs / "signing.key")
    modulus = openssl("rsa", "-in", certs / "signing.key", "-noout", "-modulus").decode().strip().split("=")[1]
    jwk = {
        "kty": "RSA",
        "kid": "docker-fixture",
        "use": "sig",
        "alg": "RS256",
        "n": b64(bytes.fromhex(modulus)),
        "e": "AQAB",
    }

    (tmp / "identity/keys.json").write_text(json.dumps({"keys": [jwk]}))

    return jwk


def distribute_certificates(certs, ca, tmp):
    """Copy each certificate and key into the mount of the container that needs it."""
    for file in ["issuer.crt", "issuer.key"]:
        shutil.copy(certs / file, tmp / "identity" / file)

    # WHY: MariaDB runs as its own user inside the container and must be able to read the mounted files.
    for file in ["ca.crt", "db.crt", "db.key"]:
        dst = tmp / "database" / file
        shutil.copy(certs / file, dst)
        dst.chmod(0o644)

    for dest in ["client", "app"]:
        shutil.copy(ca, tmp / dest / "ca.crt")


def create_server_pfx(certs, tmp):
    """Bundle the host certificate as a PKCS #12 file and return its random password."""
    pfx = secrets.token_hex(24)
    openssl(
        "pkcs12",
        "-export",
        "-out",
        tmp / "app/server.pfx",
        "-inkey",
        certs / "scim.key",
        "-in",
        certs / "scim.crt",
        "-passout",
        "stdin",
        data=(pfx + "\n").encode(),
    )

    return pfx


def sign_token(certs, jwk, subject):
    """Return a signed RS256 JWT for the subject; the subject "invalid" gets a wrong audience."""
    now = int(time.time())
    claims = {
        "sub": subject,
        "iss": "https://issuer:9443",
        "aud": "wrong" if subject == "invalid" else "doka-scim",
        "iat": now,
        "nbf": now - 5,
        "exp": now + 600,
    }

    unsigned = ".".join(b64(json.dumps(d).encode()) for d in [{"alg": "RS256", "kid": jwk["kid"]}, claims])
    signature = openssl("dgst", "-sha256", "-sign", certs / "signing.key", data=unsigned.encode())

    return unsigned + "." + b64(signature)


def base_client(subject):
    """Return the default client grant: reading and creating users with a few base fields."""

    return {
        "Subject": subject,
        "Tenant": "local",
        "Source": subject,
        "Operations": ["Read", "Search", "Create", "Patch"],
        "Read": [USER + s for s in ["id", "schemas", "userName", "displayName", "active", "meta", "meta.version"]],
        "Write": [USER + s for s in ["schemas", "userName", "displayName", "active"]],
    }


def extend_grant(client_config):
    """Add the profile, operations and fields that the scenarios expect for one client."""
    subject = client_config["Subject"]
    if subject == "okta-password":
        client_config["CompatibilityProfile"] = "Okta"
        client_config["Read"].append(USER + "password")
        client_config["Write"].append(USER + "password")

    # WHY: A second tenant reuses the source name of entra-profile to prove that tenants keep the data apart.
    if subject == "other-tenant":
        client_config.update(Tenant="second", Source="entra-profile")
        client_config["Read"].append(ASSIGNMENT + "office")
        client_config["Write"].append(ASSIGNMENT + "office")

    if subject == "okta":
        client_config["CompatibilityProfile"] = "Okta"
        client_config["Operations"].append("Replace")

        # WHY: The grant names displayName in another case to prove that field grants compare case-insensitively.
        for mode in ("Read", "Write"):
            client_config[mode].remove(USER + "displayName")
            client_config[mode].append(USER + "DISPLAYname")

        client_config["Read"].append(GROUP + "partner:displayName")

    if subject in ("entra", "entra-profile"):
        group_read = ["schemas", "id", "displayName", "members", "members.value", "members.type", "members.$ref"]
        client_config["Operations"].append("Delete")
        client_config["Read"] += [GROUP + s for s in group_read] + [
            GROUP + "meta",
            GROUP + "meta.version",
            USER + "groups",
            USER + "groups.value",
        ]

        client_config["Write"] += [GROUP + s for s in ["schemas", "displayName", "members", "members.value"]]

    if subject == "entra-profile":
        client_config["Read"].append(USER + "password")
        client_config["Write"].append(USER + "password")
        client_config["Read"].append(ASSIGNMENT + "level")
        client_config["Write"].append(ASSIGNMENT + "level")
        client_config["CompatibilityProfile"] = "Entra"
        type_metadata = "urn:ietf:params:scim:schemas:core:2.0:ResourceType:"
        client_config["Read"] += [type_metadata + field for field in ("schemas", "name", "schema", "endpoint")]


def write_app_settings(tmp, clients, pfx):
    """Write the host settings and the MariaDB environment with a fresh database password."""
    pw = secrets.token_hex(32)
    config = {
        "Logging": {"LogLevel": {"Default": "Warning"}},
        "ConnectionStrings": {
            "Scim": f"Server=db;Database=scim;User ID=fixture;Password={pw};SslMode=VerifyFull;SslCa=/app/ca.crt"
        },
        "Authentication": {"Authority": "https://issuer:9443", "Audience": "doka-scim"},
        "Scim": {"ServiceBase": "https://scim:8443/scim/v2", "Clients": clients},
        "Kestrel": {
            "Endpoints": {
                "Https": {"Url": "https://0.0.0.0:8443", "Certificate": {"Path": "/app/server.pfx", "Password": pfx}}
            }
        },
    }

    (tmp / "app/appsettings.json").write_text(json.dumps(config))
    (tmp / "db.env").write_text(
        "MARIADB_DATABASE=scim\nMARIADB_USER=fixture\nMARIADB_PASSWORD=" + pw + "\nMARIADB_RANDOM_ROOT_PASSWORD=1\n"
    )


def fixture(tmp):
    """Create every certificate, key, token and setting the containers mount from the temporary directory."""
    for name in ["tls", "identity", "client", "database", "init", "app"]:
        (tmp / name).mkdir()

    certs = tmp / "tls"
    ca = create_certificates(certs)
    jwk = create_signing_key(certs, tmp)
    distribute_certificates(certs, ca, tmp)
    pfx = create_server_pfx(certs, tmp)

    # WHY: The probe pins the host certificate instead of trusting the CA alone.
    pin = hashlib.sha256(openssl("x509", "-in", certs / "scim.crt", "-outform", "DER")).hexdigest()
    client = {"pin": pin}
    clients = []
    for subject in SUBJECTS:
        client[subject] = sign_token(certs, jwk, subject)
        if subject != "invalid":
            clients.append(base_client(subject))

    for client_config in clients:
        extend_grant(client_config)

    (tmp / "client/settings.json").write_text(json.dumps(client))
    write_app_settings(tmp, clients, pfx)


def ef_command():
    """Check the pinned images and return the dotnet-ef command line of version 10.0.16."""
    for image in [DB, DOTNET, PYTHON]:
        command("docker", "image", "inspect", image, quiet=True)

    cache = Path(os.environ.get("NUGET_PACKAGES", Path.home() / ".nuget/packages"))
    tool = cache / "dotnet-ef/10.0.16/tools/net8.0/any/dotnet-ef.dll"
    ef = ["dotnet", tool] if tool.is_file() else ["dotnet", "ef"]
    version = command(*ef, "--version", quiet=True).decode().splitlines()[-1].strip()
    if version != "10.0.16":
        raise RuntimeError("The reference fixture requires dotnet-ef 10.0.16.")

    print("EF CLI", version, flush=True)

    return ef


def publish(tmp, ef):
    """Publish the host into the app mount and write the schema script the database runs at startup."""
    command("dotnet", "publish", PROJECT, "--no-restore", "-c", "Debug", "-p:UseAppHost=false", "-o", tmp / "publish")

    # WHY: The generated appsettings.json stays behind; the fixture writes its own into the app mount.
    for entry in (tmp / "publish").iterdir():
        if entry.name != "appsettings.json":
            shutil.move(entry, tmp / "app" / entry.name)

    project = ["--no-build", "--project", PROJECT, "--context", "ReferenceContext"]
    command(*ef, "migrations", "has-pending-model-changes", *project)
    command(*ef, "migrations", "script", *project, "--output", tmp / "init/00-schema.sql")


def mount(source, target):
    """Return a read-only volume mount."""
    return f"{source}:{target}:ro"


class Network:
    """An internal Docker network and the containers started in it, removed together at the end."""

    def __init__(self, tmp):
        """Name the network uniquely and remember the fixture directory."""
        self.name = "scim-local-" + secrets.token_hex(6)
        self.tmp = tmp
        self.started = []

    def create(self):
        """Create the network without outside access and check that Docker made it internal."""
        command("docker", "network", "create", "--internal", self.name, quiet=True)
        assert command("docker", "network", "inspect", "-f", "{{.Internal}}", self.name, quiet=True).strip() == b"true"

    def start(self, alias, image, flags, args):
        """Start a detached container under the alias and return its ID."""
        ident = (
            command(
                "docker",
                "run",
                "--pull=never",
                "-d",
                "--network",
                self.name,
                "--network-alias",
                alias,
                "--name",
                self.name + "-" + alias,
                *flags,
                image,
                *args,
                quiet=True,
            )
            .decode()
            .strip()
        )

        self.started.append(ident)

        return ident

    def probe(self, mode, capture=False):
        """Run the probe in a fresh container in the network and return its output when captured."""

        return command(
            "docker",
            "run",
            "--rm",
            "--pull=never",
            "--network",
            self.name,
            "-v",
            mount(self.tmp / "client", "/client"),
            "-v",
            mount(HERE / "probe.py", "/probe.py"),
            PYTHON,
            "python",
            "/probe.py",
            mode,
            quiet=capture,
        )

    def remove(self):
        """Remove every started container with its volumes, then the network."""
        for ident in reversed(self.started):
            command("docker", "rm", "-fv", ident, quiet=True)

        command("docker", "network", "rm", self.name, quiet=True)


def wait_for_database(db):
    """Wait until MariaDB has run its init scripts and accepts clients; fail if its container stops first.

    WHY: The host needs the initialized schema at startup, and the image's own health check tells when it is there.
    The wait has no time limit, so a slow machine does not fail the run.
    """

    while subprocess.run(
        ["docker", "exec", db, "healthcheck.sh", "--connect", "--innodb_initialized"],
        stdout=subprocess.DEVNULL,
        stderr=subprocess.DEVNULL,
    ).returncode:
        if command("docker", "inspect", "-f", "{{.State.Running}}", db, quiet=True).strip() != b"true":
            raise RuntimeError("The MariaDB container stopped before its initialization finished")

        time.sleep(1)


def start_services(network):
    """Start MariaDB with TLS, the test issuer and the host; return the database and host container IDs."""
    tmp = network.tmp
    db = network.start(
        "db",
        DB,
        [
            "--env-file",
            tmp / "db.env",
            "--tmpfs",
            "/var/lib/mysql",
            "-v",
            mount(tmp / "database", "/tls"),
            "-v",
            mount(tmp / "init", "/docker-entrypoint-initdb.d"),
        ],
        ["--ssl-ca=/tls/ca.crt", "--ssl-cert=/tls/db.crt", "--ssl-key=/tls/db.key", "--require-secure-transport=ON"],
    )

    network.start(
        "issuer",
        PYTHON,
        ["-v", mount(tmp / "identity", "/identity"), "-v", mount(HERE / "probe.py", "/probe.py")],
        ["python", "/probe.py", "issuer"],
    )

    wait_for_database(db)

    app = network.start(
        "scim",
        DOTNET,
        ["-v", mount(tmp / "app", "/app"), "-w", "/app", "-e", "SSL_CERT_FILE=/app/ca.crt"],
        ["dotnet", "Doka.Scim.ReferenceHost.dll"],
    )

    # WHY: The example must stay reachable only inside the internal network.
    for ident in network.started:
        bindings = json.loads(
            command("docker", "inspect", "--format", "{{json .HostConfig.PortBindings}}", ident, quiet=True)
        )

        assert not bindings, "unexpected published container port"

    return db, app


def check_activation(app, expected):
    """Check the diagnosed state of the Entra binding of entra-profile."""
    report = json.loads(
        command(
            "docker",
            "exec",
            app,
            "dotnet",
            "Doka.Scim.ReferenceHost.dll",
            "diagnose-entra",
            "entra-profile",
            quiet=True,
        )
    )

    assert report["feature"] == "compatibility.entra" and report["state"] == expected
    assert report["reason"] and bool(report["remedy"]) == (expected == "ApprovalRequired")


def sql(db, query):
    """Run a query as the fixture user in the database container and return its tab-separated output."""

    return (
        command(
            "docker",
            "exec",
            "-i",
            db,
            "sh",
            "-ec",
            'MYSQL_PWD="$MARIADB_PASSWORD" exec mariadb --user=fixture --database=scim --batch --skip-column-names',
            data=query,
            quiet=True,
        )
        .decode()
        .strip()
    )


def verify_stored_state(db):
    """Check transport security, deactivations, password verifiers, the journal and tenant-scoped extension rows."""
    version, inactive, verifiers = sql(
        db,
        b"""SELECT VERSION(), @@require_secure_transport;
        SELECT COUNT(*) FROM Reference_ScimUsers WHERE Active=0;
        SELECT COUNT(*), COUNT(DISTINCT CASE WHEN UserName IN ('bulk-person','password-control','okta-initial')
            AND PasswordVerifier_Algorithm='argon2id' AND PasswordVerifier_AlgorithmVersion=19
            AND PasswordVerifier_MemoryKiB=19456 AND PasswordVerifier_Iterations=2 AND PasswordVerifier_Lanes=1
            AND OCTET_LENGTH(PasswordVerifier_Salt)=16 AND OCTET_LENGTH(PasswordVerifier_Tag)=32
            THEN UserName END)
        FROM Reference_ScimUsers WHERE PasswordVerifier_Algorithm IS NOT NULL;""",
    ).splitlines()

    assert version.endswith("\t1") and inactive == "2", "MariaDB durable state differs"
    assert verifiers == "3\t3", "Expected baseline verifiers on all three authorized fixture users"
    assert (
        sql(
            db,
            b"""SELECT r.SourceId,r.Revision,COUNT(j.Revision) FROM Reference_ScimResources r
            JOIN Reference_ScimUsers u ON r.StorageKey=u.StorageKey
            JOIN Reference_ScimJournalEntries j ON j.StorageKey=r.StorageKey
            WHERE u.UserName='okta-initial' GROUP BY r.StorageKey,r.SourceId,r.Revision;""",
        )
        == "okta-password\t1\t1"
    )

    assert sql(
        db,
        b"""SELECT r.TenantId,r.SourceId,a.AttributePath,
            COALESCE(a.NumberLexeme,'-'),COALESCE(OCTET_LENGTH(a.NumberOrder)>0,0)
        FROM Reference_ScimAttributeValues a JOIN Reference_ScimUsers u ON u.StorageKey=a.StorageKey
        JOIN Reference_ScimResources r ON r.StorageKey=u.StorageKey
        WHERE u.UserName='custom-user' AND a.SchemaId='urn:example:scim:schemas:extension:assignment:2.0:User'
            AND a.AttributePath IN ('level','office') ORDER BY r.TenantId;""",
    ).splitlines() == [
        "local\tentra-profile\tlevel\t10\t1",
        "second\tentra-profile\toffice\t-\t0",
    ], "Unexpected tenant-scoped extension rows"

    return version


def verify_password_removal(network, db, app):
    """Remove a password, replay the removal after a host restart and check that only that user changed."""
    control_query = b"""SELECT SHA2(CONCAT(PasswordVerifier_Salt,PasswordVerifier_Tag),256)
        FROM Reference_ScimUsers WHERE UserName='password-control';"""

    control = sql(db, control_query)
    assert len(control) == 64
    replay = json.loads(network.probe("remove-password", capture=True))
    (network.tmp / "client/replay.json").write_text(json.dumps(replay))
    journal_query = b"""SELECT r.Revision, COUNT(j.Revision), MAX(j.Revision)
        FROM Reference_ScimResources r JOIN Reference_ScimUsers u ON r.StorageKey=u.StorageKey
        JOIN Reference_ScimJournalEntries j ON j.StorageKey=r.StorageKey
        WHERE u.UserName='bulk-person' GROUP BY r.StorageKey,r.Revision;"""

    journal_before = sql(db, journal_query)
    revision, entries, latest = map(int, journal_before.split())
    assert entries > 1 and revision == latest

    # WHY: The replay runs after a restart, so the host must answer it from stored evidence, not from memory.
    command("docker", "restart", app, quiet=True)
    network.probe("replay-password-removal")
    assert sql(db, journal_query) == journal_before, "Restart replay changed the resource or its journal"
    assert (
        sql(
            db,
            b"""SELECT COUNT(*) FROM Reference_ScimUsers WHERE UserName='bulk-person'
            AND PasswordVerifier_Algorithm IS NULL AND PasswordVerifier_AlgorithmVersion IS NULL
            AND PasswordVerifier_RecordVersion IS NULL AND PasswordVerifier_Preparation IS NULL
            AND PasswordVerifier_Iterations IS NULL AND PasswordVerifier_Lanes IS NULL
            AND PasswordVerifier_MemoryKiB IS NULL
            AND PasswordVerifier_PepperReference IS NULL AND PasswordVerifier_PepperContext IS NULL
            AND PasswordVerifier_Salt IS NULL AND PasswordVerifier_Tag IS NULL;""",
        )
        == "1"
    )

    assert sql(db, control_query) == control, "The other user's verifier changed during removal"


def run():
    """Build the fixture, run the probe scenarios against the started containers and check the stored state."""
    ef = ef_command()
    with tempfile.TemporaryDirectory(prefix="doka-scim-") as work:
        tmp = Path(work).resolve()
        fixture(tmp)
        publish(tmp, ef)
        network = Network(tmp)
        network.create()
        try:
            db, app = start_services(network)
            network.probe("before-activation")
            check_activation(app, "ApprovalRequired")
            command("docker", "exec", app, "dotnet", "Doka.Scim.ReferenceHost.dll", "activate-entra", "entra-profile")
            check_activation(app, "Active")
            network.probe("exercise")
            version = verify_stored_state(db)
            verify_password_removal(network, db, app)
            print(
                "MariaDB",
                version.split()[0],
                "confirmed conditional password removal and isolation of the other verifier",
            )
        finally:
            network.remove()


if __name__ == "__main__":
    run()
