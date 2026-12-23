"""Run external commands such as docker and dotnet in the repository root.

Why Python: the scripts that orchestrate the containers are Python and need only the standard library.
"""

import subprocess
from pathlib import Path

ROOT = Path(__file__).resolve().parents[3]


def execute(*args: str | Path) -> None:
    """Run a command that writes to the terminal and fail on a non-zero exit."""
    subprocess.run([str(arg) for arg in args], check=True, cwd=ROOT)


def capture(*args: str | Path, data: bytes | None = None) -> bytes:
    """Run a command quietly, fail on a non-zero exit and return its output."""
    return subprocess.run([str(arg) for arg in args], input=data, check=True, capture_output=True, cwd=ROOT).stdout


def succeeds(*args: str | Path) -> bool:
    """Run a command, discard its output and tell whether it exited with zero."""
    result = subprocess.run([str(arg) for arg in args], check=False, capture_output=True, cwd=ROOT)

    return result.returncode == 0
