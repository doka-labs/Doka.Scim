"""Qualify migration and compiled-model code generation with a homonymous host type.

Why Python: the consumer project must be built outside the repository's MSBuild graph; a .NET driver inside the
repository would inherit Directory.Build.props and central package versions that the isolation must avoid.
"""

import argparse
import json
import os
import shutil
import tempfile
import xml.etree.ElementTree as ET
from pathlib import Path

from isolated_database import database, profile
from qualify import EF_VERSION, HERE, REPO, SCIM_VERSION, feed_settings, run, verify_doka_dependencies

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


def write_host_project(host, engine, version):
    """Write a consumer project that references the store package of the engine and return the package name."""
    project = ET.Element("Project", Sdk="Microsoft.NET.Sdk")
    properties = ET.SubElement(project, "PropertyGroup")
    for name, value in (
        ("TargetFramework", "net10.0"),
        ("OutputType", "Exe"),
        ("Nullable", "enable"),
        ("ImplicitUsings", "enable"),
        ("TreatWarningsAsErrors", "true"),
    ):
        ET.SubElement(properties, name).text = value

    ET.SubElement(properties, "DefineConstants").text = ";".join(["$(DefineConstants)", engine.upper()])
    packages = ET.SubElement(project, "ItemGroup")
    store = f"Doka.EntityFrameworkCore.Scim.{ADAPTERS[engine]}"
    ET.SubElement(packages, "PackageReference", Include=store, Version=version)
    ET.SubElement(
        packages,
        "PackageReference",
        Include="Microsoft.EntityFrameworkCore.Design",
        Version=EF_VERSION,
        PrivateAssets="all",
    )

    ET.ElementTree(project).write(host / "Host.csproj", encoding="utf-8")

    return store


def generate_model(host, env, ef, migration):
    """Add a migration, regenerate the compiled model and let the host check every generated type identity."""
    run(["dotnet", "build", "--no-restore"], host, env)
    run([ef, "migrations", "add", migration, "--namespace", "Consumer.Generated", "--no-build"], host, env)
    run(["dotnet", "build", "--no-restore"], host, env)
    run(
        [ef, "dbcontext", "optimize", "--namespace", "Consumer.Generated", "--output-dir", "Compiled", "--no-build"],
        host,
        env,
    )

    run(["dotnet", "build", "--no-restore"], host, env)
    print(run(["dotnet", "run", "--no-build", "--", "--check-model"], host, env), end="", flush=True)


def qualify_graph_identity(root, feed, version, engine, line=None, model_only=False):
    """Generate migrations and the compiled model of a host whose own type shares a SCIM type name.

    With a database the store is also created, seeded, moved to another table prefix and verified.
    """

    _, server_version = profile(engine, line)
    feed_settings(root, feed, version)
    shutil.copy(REPO / "global.json", root)
    host = root / "host"
    host.mkdir()
    shutil.copy(HERE / "GraphTypeIdentity.cs.in", host / "Program.cs")
    store = write_host_project(host, engine, version)
    env = dict(os.environ, NUGET_PACKAGES=str(root / "packages"), DOTNET_NOLOGO="1")
    env["SCIM_TEST_PREFIX"] = "App_"
    if server_version:
        env["SCIM_TEST_SERVER_VERSION"] = server_version

    if engine in DESIGN_CONNECTIONS:
        env["SCIM_TEST_CONNECTION"] = DESIGN_CONNECTIONS[engine]

    run(["dotnet", "restore", "--configfile", str(root / "NuGet.config")], host, env)
    verify_doka_dependencies(json.loads((host / "obj/project.assets.json").read_bytes()), [store])
    run(
        [
            "dotnet",
            "tool",
            "install",
            "dotnet-ef",
            "--version",
            EF_VERSION,
            "--tool-path",
            str(root / "tools"),
            "--configfile",
            str(root / "NuGet.config"),
        ],
        host,
        env,
    )

    ef = str(root / "tools/dotnet-ef")
    generate_model(host, env, ef, "Initial")
    if model_only:
        run([ef, "migrations", "has-pending-model-changes", "--no-build"], host, env)

        return

    with database(engine, False, line, database_level=150) as connection:
        if connection:
            env["SCIM_TEST_CONNECTION"] = connection

        run([ef, "database", "update", "--no-build"], host, env)
        run(["dotnet", "run", "--no-build", "--", "--seed-upgrade"], host, env)

        # WHY: Renaming the prefix regenerates every table name, which is where a homonymous type would collide.
        env["SCIM_TEST_PREFIX"] = "InstanceA_"
        shutil.rmtree(host / "Compiled")
        generate_model(host, env, ef, "RenameInventory")
        run([ef, "database", "update", "--no-build"], host, env)
        print(run(["dotnet", "run", "--no-build", "--", "--verify-upgrade"], host, env), end="")
        run([ef, "migrations", "has-pending-model-changes", "--no-build"], host, env)


if __name__ == "__main__":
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
    options = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="scim-graph-identity-") as directory:
        qualify_graph_identity(
            Path(directory),
            options.feed.resolve(),
            options.package_version,
            options.engine,
            options.server_line,
            options.model_only,
        )
