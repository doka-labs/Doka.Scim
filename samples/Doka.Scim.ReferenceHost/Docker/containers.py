"""Run containers in an internal Docker network and remove all of them together.

Why Python: it drives the Docker command line from outside the .NET build and needs only the standard library.
"""

import secrets
from collections.abc import Sequence
from pathlib import Path

from commands import capture, execute

HERE = Path(__file__).resolve().parent


def mount(source: Path, target: str) -> tuple[str, str]:
    """Return the docker flags of a read-only volume mount."""
    return "-v", f"{source}:{target}:ro"


class Network:
    """An internal Docker network and the containers started in it, removed together at the end."""

    def __init__(self, directory: Path, probe_image: str) -> None:
        """Name the network uniquely and remember the fixture directory and the image that runs the probe."""
        self.name = "scim-local-" + secrets.token_hex(6)
        self.directory = directory
        self._probe_image = probe_image
        self._started: list[str] = []

    @property
    def started(self) -> Sequence[str]:
        """The IDs of the detached containers in the order of their start."""
        return self._started

    def create(self) -> None:
        """Create the network without outside access and check that Docker made it internal."""
        capture("docker", "network", "create", "--internal", self.name)
        if capture("docker", "network", "inspect", "-f", "{{.Internal}}", self.name).strip() != b"true":
            raise RuntimeError("Docker did not make the network internal")

    def start(self, alias: str, image: str, flags: Sequence[str | Path], args: Sequence[str]) -> str:
        """Start a detached container under the alias and return its ID."""
        output = capture(
            *("docker", "run", "--pull=never", "-d"),
            *("--network", self.name, "--network-alias", alias, "--name", f"{self.name}-{alias}"),
            *flags,
            image,
            *args,
        )

        container = output.decode().strip()
        self._started.append(container)

        return container

    def run_probe(self, mode: str) -> None:
        """Run the probe in a fresh container in the network; its output goes to the terminal."""
        execute(*self._probe_command(mode))

    def capture_probe(self, mode: str) -> bytes:
        """Run the probe in a fresh container in the network and return its output."""
        return capture(*self._probe_command(mode))

    def remove(self) -> None:
        """Remove every started container with its volumes, then the network."""
        for container in reversed(self._started):
            capture("docker", "rm", "-fv", container)

        capture("docker", "network", "rm", self.name)

    def _probe_command(self, mode: str) -> list[str | Path]:
        """Return the docker command line of one probe run."""
        # WHY: The probe imports its modules as plain siblings, so all of them are mounted into one directory.
        modules = [flag for file in sorted(HERE.glob("probe*.py")) for flag in mount(file, f"/probe/{file.name}")]

        return [
            *("docker", "run", "--rm", "--pull=never", "--network", self.name),
            *mount(self.directory / "client", "/client"),
            *modules,
            *(self._probe_image, "python", "/probe/probe.py", mode),
        ]
