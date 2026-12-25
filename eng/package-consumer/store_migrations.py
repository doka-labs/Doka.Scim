"""Migrate a consumer host through several SCIM table prefixes and through a package upgrade.

Why Python: packages are consumed outside the repository's MSBuild graph; a .NET helper inside the repository would
inherit its build properties and central package versions.
"""

import shutil

from consumer_host import Consumer

PREFIXES = ("", "ScimProvider_", "MyApp_", "InstanceA_")
LAST_PREFIX = PREFIXES[-1]


def write_script(consumer: Consumer, previous: str, name: str) -> str:
    """Generate the SQL between two migrations, keep it in the workspace and return it."""
    sql = consumer.ef("migrations", "script", previous, name, "--no-build")
    (consumer.root / f"{name}.sql").write_text(sql)

    return sql


def compile_previous_model(consumer: Consumer) -> None:
    """Add a compiled model of the earlier packages to the host and check that it binds."""
    consumer.ef(
        *("dbcontext", "optimize", "--no-build", "--output-dir", "PriorCompiled", "--namespace", "Consumer.Compiled")
    )

    consumer.dotnet("build", "--no-restore")
    consumer.dotnet("run", "--no-build", "--", "verify-model")


def reject_previous_model(consumer: Consumer) -> None:
    """Check that the current packages refuse the compiled model of the earlier ones and remove that model."""
    consumer.dotnet("build", "--no-restore")
    consumer.dotnet("run", "--no-build", "--", "reject-stale-compiled")
    shutil.rmtree(consumer.host / "PriorCompiled")
    print("Incompatible prior compiled model rejected at the original prefix.", flush=True)


def upgrade_packages(consumer: Consumer, previous: str) -> str:
    """Restore the current packages over an earlier version, migrate the host and return the new migration."""
    if consumer.options.stale_compiled:
        compile_previous_model(consumer)

    consumer.restore_current()
    if consumer.options.stale_compiled:
        reject_previous_model(consumer)

    upgrade = "UpgradeScimPackages"
    consumer.scaffold(upgrade)
    write_script(consumer, previous, upgrade)
    if not consumer.design_only:
        consumer.ef("database", "update", "--no-build")
        consumer.dotnet("run", "--no-build", "--", "verify")

    print(f"{consumer.engine} package upgrade to {consumer.packages.version}: {consumer.outcome}", flush=True)

    return upgrade


def migrate_host(consumer: Consumer) -> str:
    """Create and seed the application's own tables and return the name of that migration."""
    name = "HostInitial"
    consumer.scaffold(name)
    if not consumer.design_only:
        consumer.ef("database", "update", "--no-build")
        output = consumer.dotnet("run", "--no-build", "--", "seed-host")
        print(next(line for line in output.splitlines() if line.startswith("Engine reported ")), flush=True)

    return name


def check_tables(sql: str, prefix: str, tables: list[str]) -> None:
    """Check that the generated SQL names every expected table with the prefix."""
    for table in tables:
        if prefix + table not in sql:
            raise ValueError(f"Missing {prefix + table} in generated SQL")


def migrate_prefixes(consumer: Consumer) -> None:
    """Add, script and apply one SCIM store per table prefix and check the generated SQL for its tables."""
    previous = migrate_host(consumer)
    prefixes: list[str] = list(PREFIXES)

    # WHY: PostgreSQL limits identifiers in bytes, so a prefix of two-byte characters checks that bound.
    if consumer.engine == "postgres":
        prefixes.insert(-1, "\u00c4" * 14)

    for index, prefix in enumerate(prefixes):
        consumer.env["SCIM_TEST_PREFIX"] = prefix
        if index == 1 and consumer.options.qualified_names:
            consumer.env["SCIM_TEST_QUALIFIED"] = "1"

        name = f"ScimStore{index}"
        consumer.scaffold(name)
        sql = write_script(consumer, previous, name)
        upgrades = index == 0 and consumer.options.upgrade_from is not None
        tables = ["ScimUsers", "ScimGroups"]
        check_tables(sql, prefix, tables if upgrades else [*tables, "ScimIndexKeyEnvelopes"])
        if not consumer.design_only:
            consumer.ef("database", "update", "--no-build")
            consumer.dotnet("run", "--no-build", "--", "create" if index == 0 else "verify")

        previous = upgrade_packages(consumer, name) if upgrades else name
        print(f"{consumer.engine} {name} prefix={prefix!r}: {consumer.outcome}", flush=True)


def reject_wrong_mapping(consumer: Consumer) -> None:
    """Check that the host's own assertions fail on a deliberately wrong expectation."""
    failure = "Consumer assertion failed: Mapping cardinality"
    consumer.dotnet("run", "--no-build", "--", "wrong-mapping", failure=failure)
    print("Deliberately incorrect mapping expectation failed as expected.", flush=True)


def check_accounts(consumer: Consumer) -> None:
    """Check local status and rights after SCIM changes, and that the check fails when a host ignores a deactivation."""
    consumer.dotnet("run", "--no-build", "--", "accounts")
    failure = "Consumer assertion failed: Deactivated account"
    consumer.dotnet("run", "--no-build", "--", "accounts-ignoring-deactivation", failure=failure)
    print("Account projection checked; a host that ignores a deactivation was detected.", flush=True)


def oversized_prefix(engine: str) -> str:
    """Return a table prefix that the engine cannot store."""
    # WHY: Each prefix exceeds the identifier limit of its engine together with the longest table name.
    if engine == "postgres":
        return "\u00c4" * 20

    return "X" * (105 if engine == "sqlserver" else 40)


def reject_invalid_identifiers(consumer: Consumer) -> None:
    """Check that the host refuses table prefixes and qualified names that the engine cannot store."""
    env = consumer.env
    env["SCIM_TEST_PREFIX"] = oversized_prefix(consumer.engine)
    consumer.dotnet("run", "--no-build", "--", "reject-invalid-identifier")
    env["SCIM_TEST_PREFIX"] = LAST_PREFIX
    if consumer.options.qualified_names:
        names = ("column", "schema") if consumer.engine in ("postgres", "sqlserver") else ("column",)
        for name in names:
            env["SCIM_TEST_BAD_NAME"] = name
            consumer.dotnet("run", "--no-build", "--", "reject-invalid-identifier")

        env.pop("SCIM_TEST_BAD_NAME")
