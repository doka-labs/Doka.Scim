"""Create a consumer host project outside the repository that restores packed SCIM packages and runs EF commands.

Why Python: packages are consumed outside the repository's MSBuild graph; a .NET helper inside the repository would
inherit its build properties and central package versions.
"""

import os
import shutil
from dataclasses import dataclass
from pathlib import Path

from dotnet_workspace import HERE, REPO, install_ef_tool, run
from isolated_database import DatabaseConnections
from package_feed import (
    PackageSet,
    RestoredLibrary,
    configure_feed,
    read_restored_libraries,
    read_restored_source,
    verify_doka_dependencies,
)
from sqlite_runtime import build_sqlite_lower_bound

# WHY: Design-time commands need a connection string of the right shape, but never open it.
DESIGN_CONNECTIONS = {
    "sqlite": "Data Source=host.sqlite",
    "postgres": "Host=127.0.0.1;Port=1;Database=design",
    "mariadb": "Server=127.0.0.1;Port=1;Database=design",
    "mysql": "Server=127.0.0.1;Port=1;Database=design",
    "sqlserver": "Server=127.0.0.1,1;Database=design;Integrated Security=true",
}


@dataclass(frozen=True)
class QualificationOptions:
    """The selected engine, packages and checks of a qualification.

    model_only implies design_only. The two SQL Server levels are empty when the defaults of the engine line apply.
    """

    engine: str
    line: str | None
    database_level: int | None
    ef_level: int | None
    workspace: Path | None
    feed: Path | None
    package_version: str
    upgrade_from: PackageSet | None
    stale_compiled: bool
    qualified_names: bool
    model_only: bool
    design_only: bool
    compiled: bool
    sqlite_3461: bool
    sqlite_archive: Path | None


@dataclass(frozen=True)
class SqlServerLevels:
    """The compatibility levels of the EF SQL generator and of the physical SQL Server database."""

    ef: int
    database: int


@dataclass(frozen=True)
class DatabaseTarget:
    """The database of a consumer host; the values that do not apply to its engine or run are empty."""

    server_version: str | None
    levels: SqlServerLevels | None
    connections: DatabaseConnections | None


def create_environment(root: Path, options: QualificationOptions, target: DatabaseTarget) -> dict[str, str]:
    """Return the environment of the consumer host: an own package cache, the engine and its connection."""
    env = dict(
        os.environ,
        NUGET_PACKAGES=str(root / "packages"),
        SCIM_TEST_ENGINE=options.engine,
        DOTNET_CLI_TELEMETRY_OPTOUT="1",
        DOTNET_NOLOGO="1",
    )

    # WHY: Values left over from the calling shell would change what the consumer host checks.
    for name in ("SCIM_TEST_PREFIX", "SCIM_TEST_QUALIFIED", "SCIM_TEST_BAD_NAME", "SCIM_TEST_CONNECTION"):
        env.pop(name, None)

    if options.sqlite_3461:
        env["SCIM_TEST_SQLITE_NATIVE"] = str(build_sqlite_lower_bound(root, options.sqlite_archive))

    if target.levels:
        env["SCIM_TEST_SQL_EF_LEVEL"] = str(target.levels.ef)
        env["SCIM_TEST_SQL_DB_LEVEL"] = str(target.levels.database)

    if target.server_version:
        env["SCIM_TEST_VERSION"] = target.server_version

    if target.connections:
        env["SCIM_TEST_CONNECTION"] = target.connections.consumer
        env["SCIM_TEST_TARGET_CONNECTION"] = target.connections.target
    elif options.design_only:
        env["SCIM_TEST_CONNECTION"] = DESIGN_CONNECTIONS[options.engine]
    elif options.engine != "sqlite":
        raise ValueError("Supply the connection to a fresh, disposable engine or use --design-only.")

    return env


@dataclass
class Consumer:
    """A consumer host project in a workspace outside the repository.

    packages is the qualified package set. env holds the variables of the host process; the checks change it between
    commands to select the table prefix and the names under test.
    """

    root: Path
    packages: PackageSet
    options: QualificationOptions
    env: dict[str, str]
    ef_version: str

    @property
    def host(self) -> Path:
        """The directory of the host project."""
        return self.root / "host"

    @property
    def engine(self) -> str:
        """The database engine of the host."""
        return self.options.engine

    @property
    def design_only(self) -> bool:
        """Whether the host never opens a database."""
        return self.options.design_only

    @property
    def outcome(self) -> str:
        """What a migration step did in this run."""
        return "script" if self.design_only else "script/apply/verify"

    def create(self) -> None:
        """Create the host directory with the consumer program and the repository's SDK pin."""
        self.host.mkdir()
        shutil.copy(HERE / "Program.cs", self.host)
        shutil.copy(HERE / "AccountUsage.cs", self.host)
        shutil.copy(REPO / "global.json", self.root)

    def dotnet(self, *arguments: str, failure: str | None = None) -> str:
        """Run the .NET CLI in the host directory; with a failure text the command must fail with it."""
        return run(["dotnet", *arguments], self.host, self.env, failure)

    def ef(self, *arguments: str) -> str:
        """Run dotnet-ef for the host's ApplicationContext."""
        tool = str(self.root / "tools/dotnet-ef")

        return run([tool, *arguments, "--context", "ApplicationContext"], self.host, self.env)

    def install_ef(self) -> None:
        """Install the pinned dotnet-ef into the workspace from the configured feeds."""
        install_ef_tool(self.root, self.host, self.env, self.ef_version)

    def restore_current(self) -> None:
        """Restore the qualified packages, add the README examples to the host and check the Doka dependencies."""
        ids = self._write_project(self.packages)
        shutil.copy(HERE / "ReadmeUsage.cs", self.host)
        libraries = self._restore()
        verify_doka_dependencies(libraries, ids)
        self._check_package_sources(self.packages, ids, libraries)

    def restore_previous(self, packages: PackageSet) -> None:
        """Restore an earlier package set, whose dependencies may differ from the current lock files."""
        ids = self._write_project(packages)
        libraries = self._restore()
        self._check_package_sources(packages, ids, libraries)

    def scaffold(self, name: str) -> None:
        """Add a migration, build and check that the model has no further pending changes."""
        self.ef("migrations", "add", name)
        self.dotnet("build", "--no-restore")
        self.ef("migrations", "has-pending-model-changes", "--no-build")

    def _write_project(self, packages: PackageSet) -> set[str]:
        """Point the workspace and the host project at a package set and return its package IDs."""
        ids = configure_feed(self.root, packages)
        project = (
            (HERE / "Host.csproj.in")
            .read_text()
            .replace("@SCIM_VERSION@", packages.version)
            .replace("@EF_VERSION@", self.ef_version)
        )

        (self.host / "Host.csproj").write_text(project)

        return ids

    def _restore(self) -> dict[str, RestoredLibrary]:
        """Restore the host project from the configured feeds and return its libraries."""
        self.dotnet("restore", "--configfile", str(self.root / "NuGet.config"))

        return read_restored_libraries(self.host)

    def _check_package_sources(
        self, packages: PackageSet, ids: set[str], libraries: dict[str, RestoredLibrary]
    ) -> None:
        """Check that every SCIM package of the host came from the feed of the package set."""
        for name in ids:
            if libraries[f"{name}/{packages.version}"].kind != "package":
                raise ValueError(f"Unexpected source reference: {name}")

            if read_restored_source(self.root, name, packages.version) != packages.feed.resolve():
                raise ValueError(f"Incorrect package source: {name}")
