"""Consume freshly packed SCIM NuGets from an isolated host, package cache and database.

Why Python: packages are consumed from a fresh host, package cache and database outside the repository's MSBuild
graph; a .NET driver inside the repository would inherit its build properties and central package versions.
"""

import argparse
import tempfile
from contextlib import nullcontext
from pathlib import Path

from compiled_model import qualify_compiled_model
from consumer_host import Consumer, DatabaseTarget, QualificationOptions, SqlServerLevels, create_environment
from dotnet_workspace import REPO, SCIM_VERSION, read_ef_version, run
from isolated_database import ServerImage, database, server_image
from package_feed import PackageSet
from store_migrations import (
    LAST_PREFIX,
    check_accounts,
    migrate_prefixes,
    reject_invalid_identifiers,
    reject_wrong_mapping,
)

# The highest compatibility level of each SQL Server version.
SQL_SERVER_LEVELS = {"2019": 150, "2022": 160, "2025": 170}


def add_check_arguments(parser: argparse.ArgumentParser) -> None:
    """Add the workspace and the options that select the checks."""
    parser.add_argument(
        "--workspace", type=Path, help="Create this new private directory and retain diagnostic migrations and SQL."
    )

    parser.add_argument(
        "--sqlite-3461", action="store_true", help="Run on SQLite 3.46.1, built from its published source."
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


def add_package_arguments(parser: argparse.ArgumentParser) -> None:
    """Add the options that select the packages and the names of the host."""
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


def add_engine_arguments(parser: argparse.ArgumentParser) -> None:
    """Add the options that select the database engine."""
    parser.add_argument("--engine", choices=["sqlite", "mariadb", "mysql", "postgres", "sqlserver"], default="sqlite")
    parser.add_argument(
        "--database-level", type=int, choices=[150, 160, 170], help="Physical SQL Server compatibility level."
    )

    parser.add_argument(
        "--ef-level", type=int, choices=[150, 160, 170], help="SQL Server SQL generator compatibility level."
    )

    parser.add_argument("--line", help="Pinned server alias from the database qualification matrix.")
    parser.add_argument("--design-only", action="store_true")


def create_parser() -> argparse.ArgumentParser:
    """Return the parser of the command line."""
    parser = argparse.ArgumentParser(description=__doc__)
    add_check_arguments(parser)
    add_package_arguments(parser)
    add_engine_arguments(parser)

    return parser


def check_arguments(parser: argparse.ArgumentParser, args: argparse.Namespace) -> None:
    """Stop with a usage error when options contradict each other."""
    if args.upgrade_from and (args.model_only or args.upgrade_from[1] == args.package_version):
        parser.error("Use two distinct package versions and the migration path for an upgrade.")

    if args.stale_compiled and not args.upgrade_from:
        parser.error("--stale-compiled requires --upgrade-from")

    if args.sqlite_archive and not args.sqlite_3461:
        parser.error("--sqlite-archive requires --sqlite-3461")

    if args.sqlite_3461 and (args.engine != "sqlite" or args.model_only or args.design_only):
        parser.error("--sqlite-3461 requires physical SQLite migration qualification")


def read_options(parser: argparse.ArgumentParser) -> QualificationOptions:
    """Parse and check the command line."""
    args = parser.parse_args()
    check_arguments(parser, args)
    upgrade_from: PackageSet | None = None
    if args.upgrade_from:
        previous_feed, previous_version = args.upgrade_from
        upgrade_from = PackageSet(Path(previous_feed).resolve(), previous_version)

    return QualificationOptions(
        engine=args.engine,
        line=args.line,
        database_level=args.database_level,
        ef_level=args.ef_level,
        # WHY: The dotnet commands run in folders inside the workspace, where a relative path would not resolve.
        workspace=args.workspace.resolve() if args.workspace else None,
        feed=args.feed,
        package_version=args.package_version,
        upgrade_from=upgrade_from,
        stale_compiled=args.stale_compiled,
        qualified_names=args.qualified_names,
        model_only=args.model_only,
        design_only=args.design_only or args.model_only,
        compiled=args.compiled,
        sqlite_3461=args.sqlite_3461,
        sqlite_archive=args.sqlite_archive,
    )


def select_levels(
    parser: argparse.ArgumentParser, options: QualificationOptions, image: ServerImage | None
) -> SqlServerLevels | None:
    """Return the SQL Server compatibility levels, or nothing for the other engines."""
    if options.engine != "sqlserver" or image is None:
        if options.ef_level or options.database_level:
            parser.error("Compatibility levels apply only to SQL Server.")

        return None

    maximum = SQL_SERVER_LEVELS[image.version]
    levels = SqlServerLevels(ef=options.ef_level or 150, database=options.database_level or maximum)
    if not (levels.ef <= levels.database <= maximum):
        parser.error("SQL Server requires EF level <= database level <= engine capability.")

    return levels


def prepare_packages(root: Path, options: QualificationOptions) -> PackageSet:
    """Return the package set of the given feed, or else pack the repository into a feed in the workspace."""
    version = options.package_version
    if options.feed:
        return PackageSet(options.feed.resolve(), version)

    feed = root / "feed"

    # WHY: src/Directory.Build.props sets PackageVersion itself; the version alone would not reach the packages.
    properties = (f"-p:Version={version}", f"-p:PackageVersion={version}")
    run(["dotnet", "pack", "Doka.Scim.slnx", *properties, "-o", str(feed)], REPO)

    return PackageSet(feed, version)


def qualify(consumer: Consumer) -> None:
    """Restore the packed packages into a fresh consumer host and run the migrations, checks and model build."""
    options = consumer.options
    consumer.create()
    if options.upgrade_from:
        consumer.restore_previous(options.upgrade_from)
    else:
        consumer.restore_current()

    consumer.install_ef()
    if options.model_only:
        consumer.env["SCIM_TEST_PREFIX"] = LAST_PREFIX
        if options.qualified_names:
            consumer.env["SCIM_TEST_QUALIFIED"] = "1"

        consumer.dotnet("build", "--no-restore")
        qualify_compiled_model(consumer)

        return

    migrate_prefixes(consumer)
    if not consumer.design_only:
        reject_wrong_mapping(consumer)
        check_accounts(consumer)

    if consumer.engine != "sqlite":
        reject_invalid_identifiers(consumer)

    if options.compiled:
        qualify_compiled_model(consumer)


def main() -> None:
    """Parse the options, prepare the workspace and the database and run the qualification."""
    parser = create_parser()
    options = read_options(parser)
    ef_version = read_ef_version()
    if options.workspace:
        options.workspace.mkdir(mode=0o700, parents=False, exist_ok=False)
        workspace = nullcontext(str(options.workspace))
    else:
        workspace = tempfile.TemporaryDirectory(prefix="scim-package-consumer-")

    with workspace as directory:
        root = Path(directory)
        packages = prepare_packages(root, options)
        image = server_image(options.engine, options.line)
        levels = select_levels(parser, options, image)
        server = (
            nullcontext(None)
            if options.design_only
            else database(options.engine, options.line, database_level=levels.database if levels else None)
        )

        with server as connections:
            target = DatabaseTarget(image.version if image else None, levels, connections)
            env = create_environment(root, options, target)
            qualify(Consumer(root, packages, options, env, ef_version))


if __name__ == "__main__":
    main()
