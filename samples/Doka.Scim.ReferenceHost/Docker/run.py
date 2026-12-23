"""Start the real reference host, MariaDB and a test issuer in an isolated Docker network.

Usage: python3 run.py

The script creates throwaway certificates, signing keys and client tokens, publishes the reference host, starts
MariaDB, the test issuer and the host in an internal Docker network, runs the probe against them and checks the
stored state in MariaDB. Every container and the network are removed at the end.

Why Python: it orchestrates Docker, certificates and the probe from outside the .NET build and needs only the
standard library.
"""

import tempfile
from pathlib import Path

from commands import capture
from containers import Network
from fixture import create_fixture
from host_build import find_ef_command, publish_host
from services import Images, activate_entra, check_activation, start_services
from stored_state import verify_password_removal, verify_stored_state

# WHY: Images are pinned by digest, so a run never pulls a changed image under the same tag.
IMAGES = Images(
    database="mariadb@sha256:b34e1f2b9d369e43e98f3345357ad009bbbe05ccba97c83f1ee616b6f614d021",
    host="mcr.microsoft.com/dotnet/sdk@sha256:75e4e163eab3277548a21815b44d3ac4aef3ecfd86150ab7543ba9074555dc2e",
    python="python@sha256:2dafa4c95926379dcc636436837cce19e084c7c42cf65f141e011529febca06e",
)


def check_images() -> None:
    """Check that Docker already has every pinned image."""
    for image in (IMAGES.database, IMAGES.host, IMAGES.python):
        capture("docker", "image", "inspect", image)


def exercise_host(network: Network) -> None:
    """Start the services, run the probe scenarios against them and check the stored state."""
    services = start_services(network, IMAGES)
    network.run_probe("before-activation")
    check_activation(services.host, "ApprovalRequired")
    activate_entra(services.host)
    check_activation(services.host, "Active")
    network.run_probe("exercise")
    version = verify_stored_state(services.database)
    verify_password_removal(network, services)
    print("MariaDB", version, "confirmed conditional password removal and isolation of the other verifier")


def main() -> None:
    """Build the fixture and the host, exercise the host in its own network and remove everything again."""
    check_images()
    ef = find_ef_command()
    with tempfile.TemporaryDirectory(prefix="doka-scim-") as work:
        directory = Path(work).resolve()
        create_fixture(directory)
        publish_host(directory, ef)
        network = Network(directory, IMAGES.python)
        network.create()
        try:
            exercise_host(network)
        finally:
            network.remove()


if __name__ == "__main__":
    main()
