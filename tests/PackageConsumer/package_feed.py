"""Check a feed of packed SCIM packages and the packages that a consumer restored from it.

Why Python: packages are consumed outside the repository's MSBuild graph; a .NET helper inside the repository would
inherit its build properties and central package versions.
"""

import json
import os
import xml.etree.ElementTree as ET
import zipfile
from collections.abc import Iterable, Mapping
from dataclasses import dataclass
from pathlib import Path
from typing import Any

from dotnet_workspace import REPO


@dataclass(frozen=True)
class PackageSet:
    """The SCIM packages of one version in a local feed."""

    feed: Path
    version: str


@dataclass(frozen=True)
class RestoredLibrary:
    """A library of a restored project: "package" or "project" and the content hash of a package."""

    kind: str
    sha512: str | None


def read_package_metadata(archive: zipfile.ZipFile) -> ET.Element:
    """Return the metadata element of the package's nuspec."""
    document = ET.fromstring(archive.read(next(n for n in archive.namelist() if n.endswith(".nuspec"))))
    metadata = document.find(".//{*}metadata")
    if metadata is None:
        raise ValueError(f"{archive.filename}: the nuspec has no metadata element")

    return metadata


def read_restored_libraries(project: Path) -> dict[str, RestoredLibrary]:
    """Return the libraries that the last restore of the project directory resolved, keyed by <ID>/<version>."""
    libraries: dict[str, dict[str, Any]] = json.loads((project / "obj/project.assets.json").read_bytes())["libraries"]

    return {
        identity: RestoredLibrary(library["type"], library.get("sha512")) for identity, library in libraries.items()
    }


def read_restored_source(root: Path, name: str, version: str) -> Path:
    """Return the feed from which NuGet restored a package into the package cache of the workspace."""
    metadata = root / "packages" / name.lower() / version / ".nupkg.metadata"
    source: str = json.loads(metadata.read_bytes())["source"]

    return Path(source).resolve()


def read_locked_doka_packages(project: str) -> dict[str, str]:
    """Return the content hash of every Doka package in a product lock file, keyed by <ID>/<version>."""
    lock = REPO / "src" / project / "packages.lock.json"
    packages: dict[str, dict[str, Any]] = json.loads(lock.read_bytes())["dependencies"]["net10.0"]

    return {
        f"{name}/{package['resolved']}": package["contentHash"]
        for name, package in packages.items()
        if name.startswith("Doka.") and "contentHash" in package
    }


def verify_doka_dependencies(restored: Mapping[str, RestoredLibrary], project_names: Iterable[str]) -> dict[str, str]:
    """Match the consumer's Doka runtime dependencies to the product lock files and return their content hashes."""
    verified: dict[str, str] = {}
    for project in sorted(project_names):
        for identity, expected in read_locked_doka_packages(project).items():
            library = restored.get(identity)
            if library is None or library.sha512 != expected:
                raise ValueError(f"{identity} differs from the {project} lock. Check SCIM_TEST_DEPENDENCY_FEED.")

            verified[identity] = expected

    return verified


def find_dependency_source() -> str:
    """Return the package source of the repository build: the configured feed, or else its package folder."""
    configured = os.environ.get("SCIM_TEST_DEPENDENCY_FEED")
    if configured:
        return configured

    assets = REPO / "artifacts/obj/Doka.EntityFrameworkCore.Scim/project.assets.json"
    if assets.is_file():
        restored: str = json.loads(assets.read_bytes())["project"]["restore"]["packagesPath"]

        return restored

    return os.environ.get("NUGET_PACKAGES") or str(Path.home() / ".nuget/packages")


def inspect_feed(packages: PackageSet) -> set[str]:
    """Return the package IDs of the feed.

    Every product project must have a package, and each package the expected version and its assembly.
    """
    package_ids: set[str] = set()
    for package in packages.feed.glob("*.nupkg"):
        with zipfile.ZipFile(package) as archive:
            metadata = read_package_metadata(archive)
            package_id = metadata.findtext("{*}id")
            if metadata.findtext("{*}version") != packages.version:
                raise ValueError(f"Unexpected version in {package}")

            if package_id is None or f"lib/net10.0/{package_id}.dll" not in archive.namelist():
                raise ValueError(f"Missing assembly in {package}")

            if package_id == "Doka.Scim.Testing" and "README.md" not in archive.namelist():
                raise ValueError("Missing package consumer instructions")

            package_ids.add(package_id)

    expected = {p.stem for p in (REPO / "src").glob("*/*.csproj")}
    if package_ids != expected:
        raise ValueError(f"Package inventory differs: {sorted(expected ^ package_ids)}")

    return package_ids


def write_nuget_config(root: Path, feed: Path, dependencies: str, package_ids: Iterable[str]) -> None:
    """Write a NuGet.config that takes the given packages from the feed and all others from the dependency source."""
    config = ET.Element("configuration")
    sources = ET.SubElement(config, "packageSources")
    ET.SubElement(sources, "clear")
    for key, path in (("consumer-feed", str(feed)), ("dependencies", dependencies)):
        ET.SubElement(sources, "add", key=key, value=path)

    mapping = ET.SubElement(config, "packageSourceMapping")
    local = ET.SubElement(mapping, "packageSource", key="consumer-feed")
    for name in sorted(package_ids):
        ET.SubElement(local, "package", pattern=name)

    vendors = ET.SubElement(mapping, "packageSource", key="dependencies")
    ET.SubElement(vendors, "package", pattern="*")
    ET.ElementTree(config).write(root / "NuGet.config", encoding="utf-8", xml_declaration=True)


def configure_feed(root: Path, packages: PackageSet) -> set[str]:
    """Check the packed feed, write the NuGet.config of the workspace and return the package IDs of the feed.

    Every SCIM package must come from the feed; all other packages come from the dependency source of the repository
    build.
    """
    dependencies = find_dependency_source()
    package_ids = inspect_feed(packages)
    write_nuget_config(root, packages.feed, dependencies, package_ids)

    return package_ids
