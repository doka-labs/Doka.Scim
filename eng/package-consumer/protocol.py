"""Verify the packed README outline and links and execute an isolated net10.0 Protocol-only client.

Why Python: the client must be built outside the repository's MSBuild graph; a .NET driver inside the repository
would inherit Directory.Build.props and central package versions that the isolation must avoid.
"""

import argparse
import hashlib
import json
import os
import re
import shutil
import tempfile
import xml.etree.ElementTree as ET
import zipfile
from collections.abc import Iterable, Mapping
from dataclasses import dataclass
from pathlib import Path
from typing import Any, TypedDict
from urllib.parse import urlsplit

from dotnet_workspace import HERE, REPO, SCIM_VERSION, read_package_version, run
from package_feed import (
    PackageSet,
    configure_feed,
    read_package_metadata,
    read_restored_libraries,
    read_restored_source,
    verify_doka_dependencies,
)

README_SECTIONS = [
    "Features",
    "Compatibility",
    "Installation",
    "Getting started",
    "Examples",
    "Related packages",
    "Documentation",
    "Feedback and support",
    "License",
]

JWT_BEARER = "Microsoft.AspNetCore.Authentication.JwtBearer"

HOST_PROJECT = """<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Doka.AspNetCore.Scim" Version="@SCIM_VERSION@" />
    <PackageReference Include="Doka.EntityFrameworkCore.Scim.Sqlite" Version="@SCIM_VERSION@" />
    <PackageReference Include="Microsoft.AspNetCore.Authentication.JwtBearer" Version="@JWT_BEARER_VERSION@" />
  </ItemGroup>
</Project>
"""


@dataclass(frozen=True)
class ProtocolOptions:
    """The local feed, or nothing to pack the repository, its package version and the optional evidence file."""

    feed: Path | None
    package_version: str
    evidence: Path | None


class Evidence(TypedDict):
    """The JSON document that records a successful run."""

    readme_sha256: dict[str, str]
    sdk: str
    package_sha256: dict[str, str]
    packages: list[str]
    shared_frameworks: list[dict[str, str]]
    result: str
    doka_dependency_hashes: dict[str, str]
    sqlite_host_connection: str


@dataclass(frozen=True)
class ProtocolRun:
    """The restored libraries, the shared frameworks and the output of the Protocol-only client."""

    packages: list[str]
    shared_frameworks: list[dict[str, str]]
    result: str


@dataclass(frozen=True)
class ExamplesRun:
    """The content hashes of the Doka dependencies and the output of the README examples."""

    dependency_hashes: dict[str, str]
    output: str


def check_readme(name: str, source: str) -> None:
    """Check the sections, the installation command, the examples and the links of a package README."""
    if re.findall(r"^## (.+)$", source, re.M) != README_SECTIONS or not source.startswith("# " + name + "\n"):
        raise ValueError(f"{name}: missing or unordered README sections")

    if re.findall(r"^dotnet add package (.*)$", source, re.M) != [name]:
        raise ValueError(f"{name}: check the installation command")

    # WHY: NuGet shows the README in the gallery, so examples stay short enough to read there.
    snippets: list[str] = re.findall(r"```csharp\n(.*?)\n```", source, re.S)
    limits = [40] + [25] * (len(snippets) - 1)
    if not 3 <= len(snippets) <= 5 or any(
        len(snippet.splitlines()) > limit for snippet, limit in zip(snippets, limits, strict=True)
    ):
        raise ValueError(f"{name}: expected one getting-started example and two to four short examples")

    # WHY: Relative links do not resolve on nuget.org, where the README is shown without the repository.
    links: list[str] = re.findall(r"\]\(([^)]+)\)", source)
    for link in links:
        address = urlsplit(link)
        if address.scheme != "https" or not address.hostname:
            raise ValueError(f"{name}: package README links must be absolute https URLs: {link}")


def inspect_packages(feed: Path) -> dict[str, str]:
    """Check the packed README of every package and return its SHA-256 per package ID.

    Each README must equal the source file, keep the section order, name its own installation command, hold one
    getting-started example and two to four short examples, and link only to absolute https addresses.
    """
    report: dict[str, str] = {}
    for package in sorted(feed.glob("*.nupkg")):
        with zipfile.ZipFile(package) as archive:
            metadata = read_package_metadata(archive)
            name = metadata.findtext("{*}id")
            if name is None:
                raise ValueError(f"{package.name}: the nuspec names no package ID")

            readme = archive.read("README.md")

        if metadata.findtext("{*}readme") != "README.md" or readme != (REPO / "src" / name / "README.md").read_bytes():
            raise ValueError(f"{name}: packed README differs from the declared file")

        check_readme(name, readme.decode("ascii"))
        report[name] = hashlib.sha256(readme).hexdigest()

    if len(report) != 9:
        raise ValueError("Expected nine distinct SCIM package IDs")

    return report


def read_quick_start() -> tuple[str, str]:
    """Return the program and the context of the quick start in the project README."""
    overview = (REPO / "README.md").read_text(encoding="ascii")
    section = re.search(r"^## Quick start\n(.*?)^### ", overview, re.M | re.S)
    examples = re.findall(r"^```csharp\n(.*?)^```", section.group(1), re.M | re.S) if section else []
    if len(examples) != 2:
        raise ValueError("Expected the program and the context in the quick start of the project README")

    return examples[0], examples[1]


def compile_host_registration(root: Path, version: str, env: Mapping[str, str]) -> None:
    """Compile the quick start of the project README as a host against the packed packages."""
    host = root / "host-registration"
    host.mkdir()
    project = HOST_PROJECT.replace("@SCIM_VERSION@", version)
    (host / "Host.csproj").write_text(project.replace("@JWT_BEARER_VERSION@", read_package_version(JWT_BEARER)))
    program, context = read_quick_start()
    (host / "Program.cs").write_text(program)
    (host / "ApplicationContext.cs").write_text("using Microsoft.EntityFrameworkCore;\n\n" + context)

    run(["dotnet", "restore", "--configfile", str(root / "NuGet.config")], host, env)
    run(["dotnet", "build", "--no-restore"], host, env)


def pack_feed(packages: PackageSet) -> None:
    """Pack every product project into the feed under the version of the set."""
    feed = packages.feed
    feed.mkdir()
    versions = (f"-p:Version={packages.version}", f"-p:PackageVersion={packages.version}")
    for project in sorted((REPO / "src").glob("*/*.csproj")):
        command = ["dotnet", "pack", str(project), "-c", "Release", "--no-restore", "-o", str(feed), *versions, "-m:1"]
        run(command, REPO)


def check_protocol_dependencies(root: Path, client: Path, packages: PackageSet) -> list[str]:
    """Check that the client restored only the protocol packages from the feed and return its sorted libraries."""
    libraries = read_restored_libraries(client)
    if any(library.kind != "package" for library in libraries.values()):
        raise ValueError("Protocol qualification reached a project reference")

    names = {identity.split("/")[0] for identity in libraries}
    if {name for name in names if name.startswith("Doka.")} != {"Doka.Scim", "Doka.Scim.Protocol"}:
        raise ValueError("Unexpected product dependency in the Protocol graph")

    # WHY: The shared SCIM pipeline in the protocol package protects cursors, accepted requests and events through
    # IDataProtectionProvider. Its abstractions package has no dependencies and needs no ASP.NET Core shared
    # framework, which the runtimeconfig check below still enforces; every other web or EF package stays excluded.
    if any(
        ("EntityFrameworkCore" in name or "AspNetCore" in name)
        and name != "Microsoft.AspNetCore.DataProtection.Abstractions"
        for name in names
    ):
        raise ValueError("Protocol transitively requires ASP.NET Core or EF Core")

    for name in ("Doka.Scim", "Doka.Scim.Protocol"):
        if read_restored_source(root, name, packages.version) != packages.feed:
            raise ValueError(f"{name}: local package did not come from the specified feed")

    return sorted(libraries)


def read_shared_frameworks(client: Path) -> list[dict[str, str]]:
    """Return the shared frameworks that the built client requires."""
    config = client / "bin/Debug/net10.0/Consumer.runtimeconfig.json"
    runtime: dict[str, Any] = json.loads(config.read_bytes())["runtimeOptions"]
    frameworks: list[dict[str, str]] = runtime.get("frameworks", [runtime.get("framework", {})])

    return frameworks


def run_protocol_client(root: Path, packages: PackageSet, env: Mapping[str, str]) -> ProtocolRun:
    """Run a client that references only Doka.Scim.Protocol and check that it needs no web or EF framework."""
    client = root / "client"
    client.mkdir()
    project = (HERE / "Protocol.csproj.in").read_text().replace("@SCIM_VERSION@", packages.version)
    (client / "Consumer.csproj").write_text(project)
    shutil.copy(HERE / "Protocol.cs.in", client / "Program.cs")
    run(["dotnet", "restore", "--configfile", str(root / "NuGet.config")], client, env)
    libraries = check_protocol_dependencies(root, client, packages)
    result = run(["dotnet", "run", "--no-restore"], client, env)
    frameworks = read_shared_frameworks(client)
    if [framework["name"] for framework in frameworks] != ["Microsoft.NETCore.App"]:
        raise ValueError("The protocol client depends on an additional shared framework")

    return ProtocolRun(libraries, frameworks, result.strip())


def write_examples_project(path: Path, package_ids: Iterable[str], version: str) -> None:
    """Write a console project that references the given SCIM packages."""
    project = ET.Element("Project", Sdk="Microsoft.NET.Sdk")
    group = ET.SubElement(project, "PropertyGroup")
    for key, value in [("TargetFramework", "net10.0"), ("OutputType", "Exe"), ("TreatWarningsAsErrors", "true")]:
        ET.SubElement(group, key).text = value

    items = ET.SubElement(project, "ItemGroup")
    for name in package_ids:
        ET.SubElement(items, "PackageReference", Include=name, Version=version)

    ET.ElementTree(project).write(path, encoding="utf-8")


def run_examples(root: Path, env: Mapping[str, str], package_ids: Iterable[str], version: str) -> ExamplesRun:
    """Build and run the README usage examples against the same freshly packed packages."""
    snippets = root / "examples"
    snippets.mkdir()
    write_examples_project(snippets / "Examples.csproj", package_ids, version)
    shutil.copy(HERE / "ReadmeUsage.cs", snippets)
    shutil.copy(HERE / "ReadmeUsage.Sqlite.cs.in", snippets / "ReadmeUsage.Sqlite.cs")
    run(["dotnet", "restore", "--configfile", str(root / "NuGet.config")], snippets, env)
    hashes = verify_doka_dependencies(read_restored_libraries(snippets), package_ids)
    run(["dotnet", "build", "--no-restore"], snippets, env)

    return ExamplesRun(hashes, run(["dotnet", "run", "--no-build"], snippets, env).strip())


def qualify(root: Path, packages: PackageSet) -> Evidence:
    """Qualify the packed packages from an isolated consumer in the workspace and return the evidence."""
    feed = packages.feed
    configure_feed(root, packages)
    readmes = inspect_packages(feed)
    sdk = run(["dotnet", "--version"], REPO).strip()
    package_hashes = {file.name: hashlib.sha256(file.read_bytes()).hexdigest() for file in sorted(feed.glob("*.nupkg"))}
    shutil.copy(REPO / "global.json", root)
    env = dict(os.environ, NUGET_PACKAGES=str(root / "packages"), DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1")
    client = run_protocol_client(root, packages, env)
    examples = run_examples(root, env, readmes, packages.version)
    compile_host_registration(root, packages.version, env)

    return {
        "readme_sha256": readmes,
        "sdk": sdk,
        "package_sha256": package_hashes,
        "packages": client.packages,
        "shared_frameworks": client.shared_frameworks,
        "result": client.result,
        "doka_dependency_hashes": examples.dependency_hashes,
        "sqlite_host_connection": examples.output,
    }


def read_options() -> ProtocolOptions:
    """Parse the command line."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--feed", type=Path, help="Prepacked local feed. Omit to pack all nine projects.")
    parser.add_argument("--package-version", default=SCIM_VERSION, help="Version of the packages in the feed.")
    parser.add_argument("--evidence", type=Path, help="Write the successful result as JSON.")
    args = parser.parse_args()

    return ProtocolOptions(args.feed, args.package_version, args.evidence)


def main() -> None:
    """Qualify the packages in a temporary workspace and write the evidence."""
    options = read_options()
    with tempfile.TemporaryDirectory() as directory:
        root = Path(directory)
        packages = PackageSet((options.feed or root / "feed").resolve(), options.package_version)
        if options.feed is None:
            pack_feed(packages)

        evidence = qualify(root, packages)

    if options.evidence:
        options.evidence.write_text(json.dumps(evidence, indent=2) + "\n")

    print("Nine package READMEs and the API usage probe verified. " + evidence["result"])


if __name__ == "__main__":
    main()
