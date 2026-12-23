"""Qualify migration and compiled-model code generation with a homonymous host type.

Why Python: the consumer project must be built outside the repository's MSBuild graph; a .NET driver inside the
repository would inherit Directory.Build.props and central package versions that the isolation must avoid.
"""

import argparse
import os
import shutil
import tempfile
import xml.etree.ElementTree as ET
from dataclasses import dataclass
from pathlib import Path

from dotnet_workspace import HERE, REPO, SCIM_VERSION, install_ef_tool, read_ef_version, run
from isolated_database import database, server_image
from package_feed import PackageSet, configure_feed, read_restored_libraries, verify_doka_dependencies

ADAPTERS = {
    "mariadb": "MySql",
    "mysql": "MySql",
    "postgres": "PostgreSql",
    "sqlite": "Sqlite",
    "sqlserver": "SqlServer",
}

# WHY: Design-time commands need a connection string of the right shape, but never open it.
DESIGN_CONNECTIONS = {
    "mariadb": "Server=127.0.0.1;Port=1;Database=design_only;Pooling=false",
    "mysql": "Server=127.0.0.1;Port=1;Database=design_only;Pooling=false",
    "postgres": "Host=127.0.0.1;Port=1;Database=design_only;Pooling=false",
    "sqlserver": "Server=127.0.0.1,1;Database=design_only;Integrated Security=true",
}


@dataclass(frozen=True)
class IdentityOptions:
    """The packages, the engine and the extent of the check."""

    packages: PackageSet
    engine: str
    server_line: str | None
    model_only: bool


@dataclass
class IdentityHost:
    """The consumer host in a workspace outside the repository; env holds the variables of the host process."""

    root: Path
    env: dict[str, str]

    @property
    def directory(self) -> Path:
        """The directory of the host project."""
        return self.root / "host"

    def dotnet(self, *arguments: str) -> str:
        """Run the .NET CLI in the host directory."""
        return run(["dotnet", *arguments], self.directory, self.env)

    def ef(self, *arguments: str) -> str:
        """Run dotnet-ef in the host directory."""
        return run([str(self.root / "tools/dotnet-ef"), *arguments], self.directory, self.env)


def write_host_project(host: Path, engine: str, scim_version: str, ef_version: str) -> str:
    """Write a consumer project that references the store package of the engine and return the package name."""
    project = ET.Element("Project", Sdk="Microsoft.NET.Sdk")
    properties = ET.SubElement(project, "PropertyGroup")
    for name, value in (
        ("TargetFramework", "net10.0"),
        ("OutputType", "Exe"),
        ("Nullable", "enable"),
        ("ImplicitUsings", "enable"),
        ("TreatWarningsAsErrors", "true"),
        ("DefineConstants", f"$(DefineConstants);{engine.upper()}"),
    ):
        ET.SubElement(properties, name).text = value

    packages = ET.SubElement(project, "ItemGroup")
    store = f"Doka.EntityFrameworkCore.Scim.{ADAPTERS[engine]}"
    ET.SubElement(packages, "PackageReference", Include=store, Version=scim_version)
    ET.SubElement(
        packages,
        "PackageReference",
        Include="Microsoft.EntityFrameworkCore.Design",
        Version=ef_version,
        PrivateAssets="all",
    )

    ET.ElementTree(project).write(host / "Host.csproj", encoding="utf-8")

    return store


def create_environment(root: Path, options: IdentityOptions) -> dict[str, str]:
    """Return the environment of the host: an own package cache, the first table prefix and a design connection."""
    image = server_image(options.engine, options.server_line)
    env = dict(os.environ, NUGET_PACKAGES=str(root / "packages"), DOTNET_NOLOGO="1", SCIM_TEST_PREFIX="App_")
    if image:
        env["SCIM_TEST_SERVER_VERSION"] = image.version

    if options.engine in DESIGN_CONNECTIONS:
        env["SCIM_TEST_CONNECTION"] = DESIGN_CONNECTIONS[options.engine]

    return env


def create_host(root: Path, options: IdentityOptions, ef_version: str) -> IdentityHost:
    """Create the host project, restore it from the packed feed and install dotnet-ef."""
    host = IdentityHost(root, create_environment(root, options))
    configure_feed(root, options.packages)
    shutil.copy(REPO / "global.json", root)
    host.directory.mkdir()
    shutil.copy(HERE / "GraphTypeIdentity.cs.in", host.directory / "Program.cs")
    store = write_host_project(host.directory, options.engine, options.packages.version, ef_version)
    host.dotnet("restore", "--configfile", str(root / "NuGet.config"))
    verify_doka_dependencies(read_restored_libraries(host.directory), [store])
    install_ef_tool(root, host.directory, host.env, ef_version)

    return host


def generate_model(host: IdentityHost, migration: str) -> None:
    """Add a migration, regenerate the compiled model and let the host check every generated type identity."""
    host.dotnet("build", "--no-restore")
    host.ef("migrations", "add", migration, "--namespace", "Consumer.Generated", "--no-build")
    host.dotnet("build", "--no-restore")
    host.ef("dbcontext", "optimize", "--namespace", "Consumer.Generated", "--output-dir", "Compiled", "--no-build")
    host.dotnet("build", "--no-restore")
    print(host.dotnet("run", "--no-build", "--", "--check-model"), end="", flush=True)


def rename_store(host: IdentityHost) -> None:
    """Create and seed the store, move it to another table prefix and verify its content and the model."""
    host.ef("database", "update", "--no-build")
    host.dotnet("run", "--no-build", "--", "--seed-upgrade")

    # WHY: Renaming the prefix regenerates every table name, which is where a homonymous type would collide.
    host.env["SCIM_TEST_PREFIX"] = "InstanceA_"
    shutil.rmtree(host.directory / "Compiled")
    generate_model(host, "RenameInventory")
    host.ef("database", "update", "--no-build")
    print(host.dotnet("run", "--no-build", "--", "--verify-upgrade"), end="")
    host.ef("migrations", "has-pending-model-changes", "--no-build")


def qualify_graph_identity(root: Path, options: IdentityOptions, ef_version: str) -> None:
    """Generate migrations and the compiled model of a host whose own type shares a SCIM type name.

    With a database the store is also created, seeded, moved to another table prefix and verified.
    """
    host = create_host(root, options, ef_version)
    generate_model(host, "Initial")
    if options.model_only:
        host.ef("migrations", "has-pending-model-changes", "--no-build")

        return

    with database(options.engine, options.server_line, database_level=150) as connections:
        if connections:
            host.env["SCIM_TEST_CONNECTION"] = connections.consumer

        rename_store(host)


def read_options() -> IdentityOptions:
    """Parse the command line."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--feed", type=Path, required=True)
    parser.add_argument("--package-version", default=SCIM_VERSION)
    parser.add_argument("--engine", choices=("sqlite", "mariadb", "mysql", "postgres", "sqlserver"), default="sqlite")
    parser.add_argument(
        "--model-only",
        action="store_true",
        help="Check all generated type identities and pending changes without a database.",
    )

    parser.add_argument("--server-line", help="Pinned database line, for example mysql84 or mysql97.")
    args = parser.parse_args()

    return IdentityOptions(
        packages=PackageSet(args.feed.resolve(), args.package_version),
        engine=args.engine,
        server_line=args.server_line,
        model_only=args.model_only,
    )


def main() -> None:
    """Run the check in a temporary workspace."""
    options = read_options()
    ef_version = read_ef_version()
    with tempfile.TemporaryDirectory(prefix="scim-graph-identity-") as directory:
        qualify_graph_identity(Path(directory), options, ef_version)


if __name__ == "__main__":
    main()
