"""Start MariaDB, the test issuer and the reference host, and administer the host's Entra binding.

Why Python: it drives the Docker command line from outside the .NET build and needs only the standard library.
"""

import json
import time
from dataclasses import dataclass
from typing import Any

from commands import capture, execute, succeeds
from containers import HERE, Network, mount

HOST_COMMAND = ("dotnet", "Doka.Scim.ReferenceHost.dll")
ENTRA_SOURCE = "entra-profile"


@dataclass(frozen=True)
class Images:
    """The pinned images of the containers."""

    database: str
    host: str
    python: str


@dataclass(frozen=True)
class Services:
    """The IDs of the running containers that the checks inspect."""

    database: str
    host: str


@dataclass(frozen=True)
class Diagnosis:
    """The diagnosed state of a feature, the reason for it and the remedy, which is empty when none is needed."""

    feature: str
    state: str
    reason: str
    remedy: str | None


def start_database(network: Network, image: str) -> str:
    """Start MariaDB with TLS and the schema script and return its container ID."""
    directory = network.directory
    flags = (
        *("--env-file", directory / "db.env", "--tmpfs", "/var/lib/mysql"),
        *mount(directory / "database", "/tls"),
        *mount(directory / "init", "/docker-entrypoint-initdb.d"),
    )

    tls = ("--ssl-ca=/tls/ca.crt", "--ssl-cert=/tls/db.crt", "--ssl-key=/tls/db.key", "--require-secure-transport=ON")

    return network.start("db", image, flags, tls)


def start_issuer(network: Network, image: str) -> None:
    """Start the test issuer with its certificate and the published signing key."""
    flags = (*mount(network.directory / "identity", "/identity"), *mount(HERE / "issuer.py", "/probe/issuer.py"))
    network.start("issuer", image, flags, ("python", "/probe/issuer.py"))


def wait_for_database(database: str) -> None:
    """Wait until MariaDB has run its init scripts and accepts clients; fail if its container stops first."""
    # WHY: The host needs the initialized schema at startup, and the image's own health check tells when it is there.
    # The wait has no time limit, so a slow machine does not fail the run.
    while not succeeds("docker", "exec", database, "healthcheck.sh", "--connect", "--innodb_initialized"):
        if capture("docker", "inspect", "-f", "{{.State.Running}}", database).strip() != b"true":
            raise RuntimeError("The MariaDB container stopped before its initialization finished")

        time.sleep(1)


def start_host(network: Network, image: str) -> str:
    """Start the published reference host and return its container ID."""
    flags = (*mount(network.directory / "app", "/app"), "-w", "/app", "-e", "SSL_CERT_FILE=/app/ca.crt")

    return network.start("scim", image, flags, HOST_COMMAND)


def check_unpublished(network: Network) -> None:
    """Check that no started container publishes a port."""
    # WHY: The example must stay reachable only inside the internal network.
    for container in network.started:
        bindings: object = json.loads(
            capture("docker", "inspect", "--format", "{{json .HostConfig.PortBindings}}", container)
        )

        if bindings:
            raise RuntimeError("unexpected published container port")


def start_services(network: Network, images: Images) -> Services:
    """Start the containers in the order of their dependencies and check that they stay private."""
    database = start_database(network, images.database)
    start_issuer(network, images.python)
    wait_for_database(database)
    host = start_host(network, images.host)
    check_unpublished(network)

    return Services(database, host)


def activate_entra(host: str) -> None:
    """Activate the configured Entra binding through the host's administrative command."""
    execute("docker", "exec", host, *HOST_COMMAND, "activate-entra", ENTRA_SOURCE)


def diagnose_entra(host: str) -> Diagnosis:
    """Return what the host's administrative command reports about the Entra binding."""
    report: dict[str, Any] = json.loads(capture("docker", "exec", host, *HOST_COMMAND, "diagnose-entra", ENTRA_SOURCE))

    return Diagnosis(report["feature"], report["state"], report["reason"], report["remedy"])


def check_activation(host: str, expected: str) -> None:
    """Check the state of the Entra binding and that a remedy is named only while approval is missing."""
    diagnosis = diagnose_entra(host)
    if diagnosis.feature != "compatibility.entra" or diagnosis.state != expected:
        raise RuntimeError(f"Expected the Entra binding in the state {expected}: {diagnosis}")

    if not diagnosis.reason or bool(diagnosis.remedy) != (expected == "ApprovalRequired"):
        raise RuntimeError(f"Unexpected reason or remedy for the state {expected}: {diagnosis}")
