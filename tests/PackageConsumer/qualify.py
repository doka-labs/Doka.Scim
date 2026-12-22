"""Consume freshly packed SCIM NuGets from an isolated host, package cache and database.

Why Python: packages are consumed from a fresh host, package cache and database outside the repository's MSBuild
graph; a .NET driver inside the repository would inherit its build properties and central package versions.
"""

import argparse
import hashlib
import io
import json
import os
import platform
import shutil
import subprocess
import tempfile
import urllib.request
import xml.etree.ElementTree as ET
import zipfile
from contextlib import nullcontext
from pathlib import Path

from isolated_database import database, profile

HERE = Path(__file__).resolve().parent
REPO = HERE.parents[1]
SCIM_VERSION = "10.0.0-qualification"


def ef_version():
    """Return the EF Core version of the repository build; the tool manifest must pin dotnet-ef to the same version.

    WHY: The consumer installs dotnet-ef only from the restored package folder, which holds the version of the tool
    manifest, and references the EF Core packages of the repository build.
    """

    props = ET.parse(REPO / "Directory.Packages.props")
    version = next(
        item.get("Version")
        for item in props.iter("PackageVersion")
        if item.get("Include") == "Microsoft.EntityFrameworkCore.Design"
    )

    tool = json.loads((REPO / "dotnet-tools.json").read_bytes())["tools"]["dotnet-ef"]["version"]
    if tool != version:
        raise ValueError(f"dotnet-tools.json pins dotnet-ef {tool}, Directory.Packages.props EF Core {version}.")

    return version


EF_VERSION = ef_version()
PREFIXES = ("", "ScimProvider_", "MyApp_", "InstanceA_")


def run(args, cwd, env=None, failure=None):
    """Run a command and return its output; with a failure text the command must fail and print that text."""
    result = subprocess.run(args, cwd=cwd, env=env, text=True, capture_output=True)
    if failure:
        if result.returncode == 0 or failure not in (result.stdout + result.stderr):
            raise RuntimeError(f"Expected consumer failure: {failure}")
    elif result.returncode:
        raise RuntimeError(f"{' '.join(map(str, args))}\n{result.stdout}\n{result.stderr}")

    return result.stdout


def verify_doka_dependencies(assets, project_names):
    """Match the consumer's Doka runtime dependencies to the product lock files."""
    restored = assets["libraries"]
    verified = {}
    for project in sorted(project_names):
        lock = json.loads((REPO / "src" / project / "packages.lock.json").read_bytes())
        for name, package in lock["dependencies"]["net10.0"].items():
            if not name.startswith("Doka.") or "contentHash" not in package:
                continue

            identity = f"{name}/{package['resolved']}"
            expected = package["contentHash"]
            if restored.get(identity, {}).get("sha512") != expected:
                raise ValueError(f"{identity} differs from the {project} lock. Check SCIM_TEST_DEPENDENCY_FEED.")

            verified[identity] = expected

    return verified


def feed_settings(root, feed, version):
    """Check the packed feed against the product projects and write a NuGet.config that maps each package to it.

    Every SCIM package must come from the consumer feed with the expected version and assembly; all other packages
    come from the dependency source of the repository build.
    """

    dependencies = os.environ.get("SCIM_TEST_DEPENDENCY_FEED")
    if not dependencies:
        assets = REPO / "artifacts/obj/Doka.EntityFrameworkCore.Scim/project.assets.json"
        if assets.is_file():
            dependencies = json.loads(assets.read_bytes())["project"]["restore"]["packagesPath"]
        else:
            dependencies = os.environ.get("NUGET_PACKAGES") or Path.home() / ".nuget/packages"

    package_ids = set()
    for package in feed.glob("*.nupkg"):
        with zipfile.ZipFile(package) as archive:
            document = ET.fromstring(archive.read(next(n for n in archive.namelist() if n.endswith(".nuspec"))))
            package_id = document.findtext(".//{*}metadata/{*}id")
            if document.findtext(".//{*}metadata/{*}version") != version:
                raise ValueError(f"Unexpected version in {package}")

            if f"lib/net10.0/{package_id}.dll" not in archive.namelist():
                raise ValueError(f"Missing assembly in {package}")

            if package_id == "Doka.Scim.Testing" and "README.md" not in archive.namelist():
                raise ValueError("Missing package consumer instructions")

            package_ids.add(package_id)

    expected = {p.stem for p in (REPO / "src").glob("*/*.csproj")}
    if package_ids != expected:
        raise ValueError(f"Package inventory differs: {sorted(expected ^ package_ids)}")

    config = ET.Element("configuration")
    sources = ET.SubElement(config, "packageSources")
    ET.SubElement(sources, "clear")
    for key, path in (("consumer-feed", feed), ("dependencies", dependencies)):
        ET.SubElement(sources, "add", key=key, value=str(path))

    mapping = ET.SubElement(config, "packageSourceMapping")
    local = ET.SubElement(mapping, "packageSource", key="consumer-feed")
    for name in sorted(package_ids):
        ET.SubElement(local, "package", pattern=name)

    vendors = ET.SubElement(mapping, "packageSource", key="dependencies")
    ET.SubElement(vendors, "package", pattern="*")
    ET.ElementTree(config).write(root / "NuGet.config", encoding="utf-8", xml_declaration=True)

    return package_ids


def sqlite_lower_bound(root, source_archive):
    """Build the native SQLite 3.46.1 library from its verified published source and return the library path.

    WHY: 3.46.1 is the oldest SQLite the provider supports; building it checks that the packages run on it.
    """

    if (platform.system(), platform.machine()) != ("Darwin", "arm64"):
        raise ValueError("This native-runtime qualification targets macOS ARM64.")

    if source_archive is None:
        with urllib.request.urlopen(
            "https://www.sqlite.org/2024/sqlite-amalgamation-3460100.zip", timeout=60
        ) as response:
            source_archive = io.BytesIO(response.read())

    with zipfile.ZipFile(source_archive) as archive:
        code = archive.read("sqlite-amalgamation-3460100/sqlite3.c")

    digest = "186a1baa476b6d546de155160ca6d30ff7b7e6ee375f0bb6445e1a3d180a7dad"
    if hashlib.sha3_256(code).hexdigest() != digest:
        raise ValueError("The SQLite amalgamation differs from the 3.46.1 published source hash.")

    source = root / "sqlite3.c"
    runtime = root / "libe_sqlite3.dylib"
    source.write_bytes(code)
    run(
        [
            "clang",
            "-dynamiclib",
            "-O2",
            "-DSQLITE_ENABLE_COLUMN_METADATA",
            "-DSQLITE_ENABLE_FTS5",
            "-DSQLITE_ENABLE_RTREE",
            "-o",
            str(runtime),
            str(source),
        ],
        root,
    )

    return runtime


def check_current_shape(host, engine, dotnet):
    """Change one store shape at a time in the compiled model and check that the host refuses each change."""
    compiled = host / "Compiled"
    record = compiled / "ScimResourceRecordEntityType.cs"
    cases = []
    cases.extend(
        [
            (
                compiled / "ScimIndexKeyEnvelopeEntityType.cs",
                "concurrencyToken: true,",
                "concurrencyToken: false,",
                "ScimIndexKeyEnvelope.Revision",
            ),
            (
                compiled / "ScimDeliveryMessageEntityType.cs",
                '"CollectionKey",\n',
                '"OldCollectionField",\n',
                "ScimDeliveryMessage.CollectionKey",
            ),
            (
                compiled / "ScimDeviceGrantBasisEntityType.cs",
                '"CreatorDerived",\n',
                '"OldGrantBasisField",\n',
                "device grant",
            ),
            (
                compiled / "ScimDeviceCreatorHoldEntityType.cs",
                '"Incarnation",\n',
                '"OldCreatorField",\n',
                "device grant",
            ),
        ]
    )

    if engine in ("mariadb", "mysql"):
        cases.extend(
            [
                (record, '"IdOrderPrefix",\n', '"OldOrderPrefix",\n', "IdOrderPrefix"),
                (record, "inventoryDigest, idOrderPrefix", "idOrderPrefix, inventoryDigest", "IdOrderPrefix"),
                (record, "UNHEX(LEFT(", "HEX(LEFT(", "IdOrderPrefix"),
            ]
        )

    for entity, field, length in (
        ("ScimDeliveryMessage", "OperationId", 64),
        ("ScimRecoveryRecord", "Stream", 64),
        ("ScimSetDelivery", "Transaction", 36),
    ):
        path = compiled / f"{entity}EntityType.cs"
        annotation = '"Doka:MySql:IndexPrefixLength"'
        if engine in ("mariadb", "mysql"):
            original = f"{annotation}, new[] {{ {length} }}"
            cases.append((path, original, f"{annotation}, new[] {{ 1 }}", f"{entity}.{field}"))
        else:
            source = path.read_text()
            variable = field[0].lower() + field[1:]
            single = f"new[] {{ {variable} }});"
            if annotation in source or engine == "sqlserver" and single in source:
                raise ValueError(f"{engine} compiled model included an unqualified index for {entity}.{field}.")

            if engine in ("postgres", "sqlite"):
                # Change only the shape of the index in the generated metadata.
                adjacent = "id" if entity != "ScimSetDelivery" else "key"
                cases.append((path, single, f"new[] {{ {variable}, {adjacent} }});", f"{entity}.{field}"))
                if engine == "postgres" and field == "Transaction":
                    cases.append(
                        (
                            path,
                            '"Doka:Scim:PostgreSqlIndexMethod", "hash"',
                            '"Doka:Scim:PostgreSqlIndexMethod", "btree"',
                            f"{entity}.{field}",
                        )
                    )

    originals = {path: path.read_text() for path, *_ in cases}
    try:
        # Exercise independent stale shapes in the package consumer's optimized EF model.
        for path, old, new, diagnostic in cases:
            source = originals[path]
            if source.count(old) != 1:
                raise ValueError(f"Expected exactly one compiled metadata declaration for {old!r} in {path.name}.")

            path.write_text(source.replace(old, new))
            dotnet("build", "--no-restore")
            dotnet("run", "--no-build", "--", "reject-shape", diagnostic)
            dotnet("run", "--no-build", "--", "reject-supplied-shape", diagnostic)
            path.write_text(source)
    finally:
        for path, source in originals.items():
            path.write_text(source)

    dotnet("build", "--no-restore")
    dotnet("run", "--no-build", "--", "verify-model")
    dotnet("run", "--no-build", "--", "verify-supplied-model")
    print(f"{engine} compiled EF model: {len(cases)} incompatible same-prefix shapes rejected", flush=True)


def consumer_environment(root, options, connection, version):
    """Return the environment of the consumer host: an own package cache, the engine and its connection."""
    engine = options.engine
    env = dict(
        os.environ,
        NUGET_PACKAGES=str(root / "packages"),
        SCIM_TEST_ENGINE=engine,
        DOTNET_CLI_TELEMETRY_OPTOUT="1",
        DOTNET_NOLOGO="1",
    )

    # WHY: Values left over from the calling shell would change what the consumer host checks.
    for name in ("SCIM_TEST_PREFIX", "SCIM_TEST_QUALIFIED", "SCIM_TEST_BAD_NAME", "SCIM_TEST_CONNECTION"):
        env.pop(name, None)

    if options.sqlite_3461:
        env["SCIM_TEST_SQLITE_NATIVE"] = str(sqlite_lower_bound(root, options.sqlite_archive))

    if engine == "sqlserver":
        env["SCIM_TEST_SQL_EF_LEVEL"] = str(options.ef_level)
        env["SCIM_TEST_SQL_DB_LEVEL"] = str(options.database_level)

    if version:
        env["SCIM_TEST_VERSION"] = version

    if connection:
        env["SCIM_TEST_CONNECTION"] = connection
        env["SCIM_TEST_TARGET_CONNECTION"] = connection.replace("Database=consumer;", "Database=consumer_target;")

    if engine != "sqlite" and not connection and not options.design_only:
        raise ValueError("Supply the connection to a fresh, disposable engine or use --design-only.")

    # WHY: Design-time commands need a connection string of the right shape, but never open it.
    if options.design_only and not connection:
        env["SCIM_TEST_CONNECTION"] = {
            "sqlite": "Data Source=host.sqlite",
            "postgres": "Host=127.0.0.1;Port=1;Database=design",
            "mariadb": "Server=127.0.0.1;Port=1;Database=design",
            "mysql": "Server=127.0.0.1;Port=1;Database=design",
            "sqlserver": "Server=127.0.0.1,1;Database=design;Integrated Security=true",
        }[engine]

    return env


class Consumer:
    """A consumer host project outside the repository that restores the packed packages and runs EF commands."""

    def __init__(self, root, feed, options, env):
        """Create the host directory with the consumer program and the repository's SDK pin."""
        self.root = root
        self.feed = feed
        self.options = options
        self.engine = options.engine
        self.design_only = options.design_only
        self.env = env
        self.host = root / "host"
        self.host.mkdir()
        shutil.copy(HERE / "Program.cs", self.host)
        shutil.copy(REPO / "global.json", root)

    def dotnet(self, *arguments, failure=None):
        """Run the .NET CLI in the host directory; with a failure text the command must fail with it."""
        return run(["dotnet", *arguments], self.host, self.env, failure)

    def restore(self, source, package_version, current):
        """Restore the host against one feed and check that every SCIM package came from that feed."""
        ids = feed_settings(self.root, source, package_version)
        project = (
            (HERE / "Host.csproj.in")
            .read_text()
            .replace("@SCIM_VERSION@", package_version)
            .replace("@EF_VERSION@", EF_VERSION)
        )

        (self.host / "Host.csproj").write_text(project)
        if current:
            shutil.copy(HERE / "ReadmeUsage.cs", self.host)

        self.dotnet("restore", "--configfile", str(self.root / "NuGet.config"))
        assets = json.loads((self.host / "obj/project.assets.json").read_text())
        if current:
            verify_doka_dependencies(assets, ids)

        for name in ids:
            if assets["libraries"][f"{name}/{package_version}"]["type"] != "package":
                raise ValueError(f"Unexpected source reference: {name}")

            meta = self.root / "packages" / name.lower() / package_version / ".nupkg.metadata"
            if Path(json.loads(meta.read_text())["source"]).resolve() != source.resolve():
                raise ValueError(f"Incorrect package source: {name}")

    def install_ef(self):
        """Install the pinned dotnet-ef into the workspace from the configured feeds."""
        self.dotnet(
            "tool",
            "install",
            "dotnet-ef",
            "--version",
            EF_VERSION,
            "--tool-path",
            str(self.root / "tools"),
            "--configfile",
            str(self.root / "NuGet.config"),
        )

    def ef(self, *args):
        """Run dotnet-ef for the host's ApplicationContext."""
        return run([str(self.root / "tools/dotnet-ef"), *args, "--context", "ApplicationContext"], self.host, self.env)

    def scaffold(self, name):
        """Add a migration, build and check that the model has no further pending changes."""
        self.ef("migrations", "add", name)
        self.dotnet("build", "--no-restore")
        self.ef("migrations", "has-pending-model-changes", "--no-build")

    def compile_model(self):
        """Generate the compiled EF model and check that it binds and refuses an incompatible store shape."""
        self.ef("dbcontext", "optimize", "--no-build", "--output-dir", "Compiled", "--namespace", "Consumer.Compiled")
        self.dotnet("build", "--no-restore")
        self.dotnet("run", "--no-build", "--", "verify-model")
        if not self.design_only:
            self.dotnet("run", "--no-build", "--", "verify-compiled")

        check_current_shape(self.host, self.engine, self.dotnet)
        if self.engine == "sqlserver":
            # WHY: A compiled model is bound to the SQL generator level it was built for.
            level = self.env["SCIM_TEST_SQL_EF_LEVEL"]
            self.env["SCIM_TEST_SQL_EF_LEVEL"] = "150" if level != "150" else "170"
            self.dotnet("run", "--no-build", "--", "reject-wrong-compiled")
            self.env["SCIM_TEST_SQL_EF_LEVEL"] = level
            print(
                "SQL Server compiled model refused a different SQL generator level at the original prefix.", flush=True
            )

        self.env["SCIM_TEST_PREFIX"] = "Unrelated_"
        self.dotnet("run", "--no-build", "--", "reject-wrong-compiled")
        print(f"{self.engine} compiled EF model: built, bound and incompatible prefix rejected", flush=True)

    def outcome(self):
        """Describe what a migration step did in this run."""
        return "script" if self.design_only else "script/apply/verify"


def upgrade_packages(consumer, previous):
    """Restore the current packages over an earlier version, migrate the host and return the new migration."""
    options = consumer.options
    if options.stale_compiled:
        consumer.ef(
            "dbcontext",
            "optimize",
            "--no-build",
            "--output-dir",
            "PriorCompiled",
            "--namespace",
            "Consumer.Compiled",
        )

        consumer.dotnet("build", "--no-restore")
        consumer.dotnet("run", "--no-build", "--", "verify-model")

    consumer.restore(consumer.feed, options.package_version, True)
    if options.stale_compiled:
        consumer.dotnet("build", "--no-restore")
        consumer.dotnet("run", "--no-build", "--", "reject-stale-compiled")
        shutil.rmtree(consumer.host / "PriorCompiled")
        print("Incompatible prior compiled model rejected at the original prefix.", flush=True)

    upgrade = "UpgradeScimPackages"
    consumer.scaffold(upgrade)
    sql = consumer.ef("migrations", "script", previous, upgrade, "--no-build")
    (consumer.root / f"{upgrade}.sql").write_text(sql)
    if not consumer.design_only:
        consumer.ef("database", "update", "--no-build")
        consumer.dotnet("run", "--no-build", "--", "verify")

    print(f"{consumer.engine} package upgrade to {options.package_version}: {consumer.outcome()}", flush=True)

    return upgrade


def migrate_prefixes(consumer):
    """Add, script and apply one SCIM store per table prefix and check the generated SQL for its tables."""
    options = consumer.options
    env = consumer.env
    consumer.scaffold("HostInitial")
    if not consumer.design_only:
        consumer.ef("database", "update", "--no-build")
        output = consumer.dotnet("run", "--no-build", "--", "seed-host")
        print(next(line for line in output.splitlines() if line.startswith("Engine reported ")), flush=True)

    previous = "HostInitial"
    prefixes = list(PREFIXES)

    # WHY: PostgreSQL limits identifiers in bytes, so a prefix of two-byte characters checks that bound.
    if consumer.engine == "postgres":
        prefixes.insert(-1, "\u00c4" * 14)

    for index, prefix in enumerate(prefixes):
        env["SCIM_TEST_PREFIX"] = prefix
        if index == 1 and options.qualified_names:
            env["SCIM_TEST_QUALIFIED"] = "1"

        name = f"ScimStore{index}"
        consumer.scaffold(name)
        sql = consumer.ef("migrations", "script", previous, name, "--no-build")
        (consumer.root / f"{name}.sql").write_text(sql)
        expected_tables = ["ScimUsers", "ScimGroups"]
        if index > 0 or not options.upgrade_from:
            expected_tables.append("ScimIndexKeyEnvelopes")

        for table in expected_tables:
            if prefix + table not in sql:
                raise ValueError(f"Missing {prefix + table} in generated SQL")

        if not consumer.design_only:
            consumer.ef("database", "update", "--no-build")
            consumer.dotnet("run", "--no-build", "--", "create" if index == 0 else "verify")

        previous = name
        if index == 0 and options.upgrade_from:
            previous = upgrade_packages(consumer, previous)

        print(f"{consumer.engine} {name} prefix={prefix!r}: {consumer.outcome()}", flush=True)


def reject_invalid_identifiers(consumer):
    """Check that the host refuses table prefixes and qualified names that the engine cannot store."""
    env = consumer.env

    # WHY: Each prefix exceeds the identifier limit of its engine together with the longest table name.
    env["SCIM_TEST_PREFIX"] = (
        "\u00c4" * 20 if consumer.engine == "postgres" else "X" * (105 if consumer.engine == "sqlserver" else 40)
    )

    consumer.dotnet("run", "--no-build", "--", "reject-invalid-identifier")
    env["SCIM_TEST_PREFIX"] = PREFIXES[-1]
    if consumer.options.qualified_names:
        names = ("column", "schema") if consumer.engine in ("postgres", "sqlserver") else ("column",)
        for name in names:
            env["SCIM_TEST_BAD_NAME"] = name
            consumer.dotnet("run", "--no-build", "--", "reject-invalid-identifier")

        env.pop("SCIM_TEST_BAD_NAME")


def qualify(root, feed, options, connection, version):
    """Restore the packed packages into a fresh consumer host and run the migrations, checks and model build."""
    consumer = Consumer(root, feed, options, consumer_environment(root, options, connection, version))
    if options.upgrade_from:
        initial_feed, initial_version = options.upgrade_from
        consumer.restore(Path(initial_feed).resolve(), initial_version, False)
    else:
        consumer.restore(feed, options.package_version, True)

    consumer.install_ef()
    if options.model_only:
        consumer.env["SCIM_TEST_PREFIX"] = PREFIXES[-1]
        if options.qualified_names:
            consumer.env["SCIM_TEST_QUALIFIED"] = "1"

        consumer.dotnet("build", "--no-restore")
        consumer.compile_model()

        return

    migrate_prefixes(consumer)
    if not consumer.design_only:
        consumer.dotnet(
            "run", "--no-build", "--", "wrong-mapping", failure="Consumer assertion failed: Mapping cardinality"
        )

        print("Deliberately incorrect mapping expectation failed as expected.", flush=True)

    if consumer.engine != "sqlite":
        reject_invalid_identifiers(consumer)

    if options.compiled:
        consumer.compile_model()


def main():
    """Parse the options, prepare the workspace and the database and run the qualification."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "--workspace", type=Path, help="Create this new private directory and retain diagnostic migrations and SQL."
    )

    parser.add_argument(
        "--sqlite-3461", action="store_true", help="Check the published SQLite 3.46.1 source on macOS ARM64."
    )

    parser.add_argument(
        "--sqlite-archive",
        type=Path,
        help="Local copy of the official 3.46.1 amalgamation ZIP for --sqlite-3461; the source digest is verified.",
    )

    parser.add_argument(
        "--model-only", action="store_true", help="Compile and bind the model without opening a database."
    )

    parser.add_argument(
        "--compiled", action="store_true", help="Generate, compile and exercise the external EF compiled model."
    )

    parser.add_argument(
        "--feed", type=Path, help="Local feed populated with the selected version of all SCIM packages."
    )

    parser.add_argument("--package-version", default=SCIM_VERSION)
    parser.add_argument(
        "--upgrade-from",
        nargs=2,
        metavar=("PREVIOUS_FEED", "PREVIOUS_VERSION"),
        help="Seed an earlier package version, then upgrade through a fresh host migration.",
    )

    parser.add_argument(
        "--stale-compiled",
        action="store_true",
        help="Also test an earlier compilable host model with a different required store shape.",
    )

    parser.add_argument(
        "--qualified-names", action="store_true", help="Rename the cursor table using explicit quoted host names."
    )

    parser.add_argument("--engine", choices=["sqlite", "mariadb", "mysql", "postgres", "sqlserver"], default="sqlite")
    parser.add_argument(
        "--database-level", type=int, choices=[150, 160, 170], help="Physical SQL Server compatibility level."
    )

    parser.add_argument(
        "--ef-level", type=int, choices=[150, 160, 170], help="SQL Server SQL generator compatibility level."
    )

    parser.add_argument("--line", help="Pinned server alias from the database qualification matrix.")
    parser.add_argument("--design-only", action="store_true")
    args = parser.parse_args()
    if args.upgrade_from and (args.model_only or args.upgrade_from[1] == args.package_version):
        parser.error("Use two distinct package versions and the migration path for an upgrade.")

    if args.stale_compiled and not args.upgrade_from:
        parser.error("--stale-compiled requires --upgrade-from")

    if args.sqlite_archive and not args.sqlite_3461:
        parser.error("--sqlite-archive requires --sqlite-3461")

    if args.sqlite_3461 and (args.engine != "sqlite" or args.model_only or args.design_only):
        parser.error("--sqlite-3461 requires physical SQLite migration qualification")

    args.design_only = args.design_only or args.model_only
    if args.workspace:
        args.workspace.mkdir(mode=0o700, parents=False, exist_ok=False)

    with (
        nullcontext(args.workspace) if args.workspace else tempfile.TemporaryDirectory(prefix="scim-package-consumer-")
    ) as directory:
        root = Path(directory)
        feed = args.feed.resolve() if args.feed else root / "feed"
        if not args.feed:
            # WHY: src/Directory.Build.props sets PackageVersion itself; the version alone would not reach the packages.
            version = args.package_version
            run(
                [
                    "dotnet",
                    "pack",
                    "Doka.Scim.slnx",
                    f"-p:Version={version}",
                    f"-p:PackageVersion={version}",
                    "-o",
                    str(feed),
                ],
                REPO,
            )

        _, version = profile(args.engine, args.line)
        if args.engine == "sqlserver":
            maximum = {"2019": 150, "2022": 160, "2025": 170}[version]
            args.database_level = args.database_level or maximum
            args.ef_level = args.ef_level or 150
            if not (args.ef_level <= args.database_level <= maximum):
                parser.error("SQL Server requires EF level <= database level <= engine capability.")
        elif args.ef_level or args.database_level:
            parser.error("Compatibility levels apply only to SQL Server.")

        with database(args.engine, args.design_only, args.line, args.database_level) as connection:
            qualify(root, feed, args, connection, version)


if __name__ == "__main__":
    main()
