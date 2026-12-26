"""Run commands and name the repository paths and versions of the package qualification.

Why Python: packages are consumed outside the repository's MSBuild graph; a .NET helper inside the repository would
inherit its build properties and central package versions.
"""

import json
import subprocess
import xml.etree.ElementTree as ET
from collections.abc import Mapping, Sequence
from pathlib import Path

HERE = Path(__file__).resolve().parent
REPO = HERE.parents[1]
SCIM_VERSION = "10.0.0-qualification"


def run(args: Sequence[str], cwd: Path, env: Mapping[str, str] | None = None, failure: str | None = None) -> str:
    """Run a command and return its output; with a failure text the command must fail and print that text."""
    result = subprocess.run(args, cwd=cwd, env=env, text=True, capture_output=True, check=False)
    if failure:
        if result.returncode == 0 or failure not in (result.stdout + result.stderr):
            raise RuntimeError(f"Expected consumer failure: {failure}\n{result.stdout}\n{result.stderr}")
    elif result.returncode:
        raise RuntimeError(f"{' '.join(args)}\n{result.stdout}\n{result.stderr}")

    return result.stdout


def read_package_version(name: str) -> str:
    """Return the version the repository build sets for a package."""
    props = ET.parse(REPO / "Directory.Packages.props")
    items = props.iter("PackageVersion")
    version = next((item.get("Version") for item in items if item.get("Include") == name), None)
    if version is None:
        raise ValueError(f"Directory.Packages.props sets no version for {name}.")

    return version


def read_ef_version() -> str:
    """Return the EF Core version of the repository build; the tool manifest must pin dotnet-ef to the same version."""
    version = read_package_version("Microsoft.EntityFrameworkCore.Design")

    # WHY: The consumer installs dotnet-ef only from the restored package folder, which holds the version of the tool
    # manifest, and references the EF Core packages of the repository build.
    tool: str = json.loads((REPO / "dotnet-tools.json").read_bytes())["tools"]["dotnet-ef"]["version"]
    if tool != version:
        raise ValueError(f"dotnet-tools.json pins dotnet-ef {tool}, Directory.Packages.props EF Core {version}.")

    return version


def install_ef_tool(root: Path, host: Path, env: Mapping[str, str], version: str) -> None:
    """Install dotnet-ef into the tools folder of the workspace from the feeds of its NuGet.config."""
    run(
        [
            *("dotnet", "tool", "install", "dotnet-ef", "--version", version),
            *("--tool-path", str(root / "tools"), "--configfile", str(root / "NuGet.config")),
        ],
        host,
        env,
    )
