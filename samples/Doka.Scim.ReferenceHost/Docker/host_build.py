"""Publish the reference host and generate the schema script of its checked-in EF migrations.

Why Python: it drives the .NET SDK from outside the .NET build and needs only the standard library.
"""

import os
import shutil
from pathlib import Path

from commands import capture, execute

PROJECT = Path(__file__).resolve().parents[1]
EF_VERSION = "10.0.16"

type EfCommand = tuple[str | Path, ...]


def find_ef_command() -> EfCommand:
    """Return the dotnet-ef command line and check that it is the required version."""
    cache = Path(os.environ.get("NUGET_PACKAGES", Path.home() / ".nuget/packages"))
    tool = cache / f"dotnet-ef/{EF_VERSION}/tools/net8.0/any/dotnet-ef.dll"
    ef: EfCommand = ("dotnet", tool) if tool.is_file() else ("dotnet", "ef")
    version = capture(*ef, "--version").decode().splitlines()[-1].strip()
    if version != EF_VERSION:
        raise RuntimeError(f"The reference fixture requires dotnet-ef {EF_VERSION}.")

    print("EF CLI", version, flush=True)

    return ef


def publish_host(directory: Path, ef: EfCommand) -> None:
    """Publish the host into the app mount and write the schema script the database runs at startup."""
    output = directory / "publish"
    execute("dotnet", "publish", PROJECT, "--no-restore", "-c", "Debug", "-p:UseAppHost=false", "-o", output)

    # WHY: The generated appsettings.json stays behind; the fixture writes its own into the app mount.
    for entry in output.iterdir():
        if entry.name != "appsettings.json":
            shutil.move(entry, directory / "app" / entry.name)

    project = ("--no-build", "--project", PROJECT, "--context", "ReferenceContext")
    execute(*ef, "migrations", "has-pending-model-changes", *project)
    execute(*ef, "migrations", "script", *project, "--output", directory / "init/00-schema.sql")
