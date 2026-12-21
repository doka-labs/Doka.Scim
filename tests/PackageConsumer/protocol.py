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
import textwrap
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path
from urllib.parse import urlsplit

from qualify import HERE, REPO, SCIM_VERSION, feed_settings, run, verify_doka_dependencies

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


def inspect_packages(feed):
    """Check the packed README of every package and return its SHA-256 per package ID.

    Each README must equal the source file, keep the section order, name its own installation command, hold one
    getting-started example and two to four short examples, and link only to absolute https addresses.
    """

    report = {}
    for package in sorted(feed.glob("*.nupkg")):
        with zipfile.ZipFile(package) as archive:
            spec = ET.fromstring(archive.read(next(n for n in archive.namelist() if n.endswith(".nuspec"))))
            metadata = spec.find(".//{*}metadata")
            name = metadata.findtext("{*}id")
            readme = archive.read("README.md")
            if (
                metadata.findtext("{*}readme") != "README.md"
                or readme != (REPO / "src" / name / "README.md").read_bytes()
            ):
                raise ValueError(f"{name}: packed README differs from the declared file")

            source = readme.decode("ascii")
            if re.findall(r"^## (.+)$", source, re.M) != README_SECTIONS or not source.startswith("# " + name + "\n"):
                raise ValueError(f"{name}: missing or unordered README sections")

            if re.findall(r"^dotnet add package (.*)$", source, re.M) != [name]:
                raise ValueError(f"{name}: check the installation command")

            # WHY: NuGet shows the README in the gallery, so examples stay short enough to read there.
            snippets = re.findall(r"```csharp\n(.*?)\n```", source, re.S)
            limits = [40] + [25] * (len(snippets) - 1)
            if not 3 <= len(snippets) <= 5 or any(
                len(snippet.splitlines()) > limit for snippet, limit in zip(snippets, limits)
            ):
                raise ValueError(f"{name}: expected one getting-started example and two to four short examples")

            # WHY: Relative links do not resolve on nuget.org, where the README is shown without the repository.
            for link in re.findall(r"\]\(([^)]+)\)", source):
                address = urlsplit(link)
                if address.scheme != "https" or not address.hostname:
                    raise ValueError(f"{name}: package README links must be absolute https URLs: {link}")

            report[name] = hashlib.sha256(readme).hexdigest()

    if len(report) != 9:
        raise ValueError("Expected nine distinct SCIM package IDs")

    return report


def compile_host_registration(root, env):
    """Compile the quick start of the project README as a host registration against the packed packages."""
    host = root / "host-registration"
    host.mkdir()
    (host / "Host.csproj").write_text(f"""<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Library</OutputType>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
  <ItemGroup>
    <PackageReference Include="Doka.AspNetCore.Scim" Version="{SCIM_VERSION}" />
    <PackageReference Include="Doka.EntityFrameworkCore.Scim.MySql" Version="{SCIM_VERSION}" />
  </ItemGroup>
</Project>
""")

    overview = (REPO / "README.md").read_text(encoding="ascii")
    integration = re.search(r"^## Quick start\n.*?^```csharp\n(.*?)\n```", overview, re.M | re.S)
    if integration is None:
        raise ValueError("Missing quick start example in the project README")

    imports, registration = integration.group(1).split("\n\n", 1)
    (host / "HostRegistration.cs").write_text(f"""{imports}

internal static class HostRegistration
{{
    internal static void Configure<ApplicationContext, ApplicationResourceAccess>(
        WebApplicationBuilder builder, string connectionString)
        where ApplicationContext : DbContext
        where ApplicationResourceAccess : class, IScimProvisioningAccessResolver
    {{
{textwrap.indent(registration, "        ")}
    }}
}}
""")

    run(["dotnet", "restore", "--configfile", str(root / "NuGet.config")], host, env)
    verify_doka_dependencies(
        json.loads((host / "obj/project.assets.json").read_bytes()), ["Doka.EntityFrameworkCore.Scim.MySql"]
    )

    run(["dotnet", "build", "--no-restore"], host, env)


def pack_feed(feed):
    """Pack every product project into the feed under the qualification version."""
    feed.mkdir()
    for project in sorted((REPO / "src").glob("*/*.csproj")):
        run(
            [
                "dotnet",
                "pack",
                str(project),
                "-c",
                "Release",
                "--no-restore",
                "-o",
                str(feed),
                "-p:Version=" + SCIM_VERSION,
                "-p:PackageVersion=" + SCIM_VERSION,
                "-m:1",
            ],
            REPO,
        )


def run_protocol_client(root, feed, env, report):
    """Run a client that references only Doka.Scim.Protocol and check that it needs no web or EF framework."""
    client = root / "client"
    client.mkdir()
    (client / "Consumer.csproj").write_text(
        (HERE / "Protocol.csproj.in").read_text().replace("@SCIM_VERSION@", SCIM_VERSION)
    )

    shutil.copy(HERE / "Protocol.cs.in", client / "Program.cs")
    run(["dotnet", "restore", "--configfile", str(root / "NuGet.config")], client, env)
    assets = json.loads((client / "obj/project.assets.json").read_text())
    libraries = assets["libraries"]
    if any(item["type"] != "package" for item in libraries.values()):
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

    for name in ["Doka.Scim", "Doka.Scim.Protocol"]:
        origin = root / "packages" / name.lower() / SCIM_VERSION / ".nupkg.metadata"
        if Path(json.loads(origin.read_text())["source"]).resolve() != feed:
            raise ValueError(f"{name}: local package did not come from the specified feed")

    result = run(["dotnet", "run", "--no-restore"], client, env)
    runtime = json.loads((client / "bin/Debug/net10.0/Consumer.runtimeconfig.json").read_text())["runtimeOptions"]
    refs = runtime.get("frameworks", [runtime.get("framework", {})])
    if [framework["name"] for framework in refs] != ["Microsoft.NETCore.App"]:
        raise ValueError("The protocol client depends on an additional shared framework")

    report.update(packages=sorted(libraries), shared_frameworks=refs, result=result.strip())


def compile_examples(root, env, report):
    """Build and run the README usage examples against the same freshly packed packages."""
    snippets = root / "examples"
    snippets.mkdir()
    project = ET.Element("Project", Sdk="Microsoft.NET.Sdk")
    group = ET.SubElement(project, "PropertyGroup")
    for key, value in [("TargetFramework", "net10.0"), ("OutputType", "Exe"), ("TreatWarningsAsErrors", "true")]:
        ET.SubElement(group, key).text = value

    items = ET.SubElement(project, "ItemGroup")
    for name in report["readme_sha256"]:
        ET.SubElement(items, "PackageReference", Include=name, Version=SCIM_VERSION)

    ET.ElementTree(project).write(snippets / "Examples.csproj", encoding="utf-8")
    shutil.copy(HERE / "ReadmeUsage.cs", snippets)
    shutil.copy(HERE / "ReadmeUsage.Sqlite.cs.in", snippets / "ReadmeUsage.Sqlite.cs")
    run(["dotnet", "restore", "--configfile", str(root / "NuGet.config")], snippets, env)
    report["doka_dependency_hashes"] = verify_doka_dependencies(
        json.loads((snippets / "obj/project.assets.json").read_bytes()), report["readme_sha256"]
    )

    run(["dotnet", "build", "--no-restore"], snippets, env)
    report["sqlite_host_connection"] = run(["dotnet", "run", "--no-build"], snippets, env).strip()


def qualify(feed):
    """Qualify the packed packages from an isolated consumer and return the evidence report."""
    with tempfile.TemporaryDirectory() as temporary:
        root = Path(temporary)
        if feed is None:
            feed = root / "feed"
            pack_feed(feed)

        feed = feed.resolve()
        feed_settings(root, feed, SCIM_VERSION)
        report = {
            "readme_sha256": inspect_packages(feed),
            "sdk": run(["dotnet", "--version"], REPO).strip(),
            "package_sha256": {
                file.name: hashlib.sha256(file.read_bytes()).hexdigest() for file in sorted(feed.glob("*.nupkg"))
            },
        }

        shutil.copy(REPO / "global.json", root)
        env = dict(
            os.environ, NUGET_PACKAGES=str(root / "packages"), DOTNET_NOLOGO="1", DOTNET_CLI_TELEMETRY_OPTOUT="1"
        )

        run_protocol_client(root, feed, env, report)
        compile_examples(root, env, report)
        compile_host_registration(root, env)

        return report


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--feed", type=Path, help="Prepacked local feed. Omit to pack all nine projects.")
    parser.add_argument("--evidence", type=Path, help="Write the successful result as JSON.")
    args = parser.parse_args()
    evidence = qualify(args.feed)
    if args.evidence:
        args.evidence.write_text(json.dumps(evidence, indent=2) + "\n")

    print("Nine package READMEs and the API usage probe verified. " + evidence["result"])
