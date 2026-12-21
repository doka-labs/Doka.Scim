"""Start one loopback-only, pinned server for the package-consumer migration test.

Why Python: it serves the package-consumer scripts, which run outside the repository's MSBuild graph.
"""

import os
import platform
import secrets
import subprocess
import time
import uuid
from contextlib import contextmanager
from pathlib import Path

PINS = Path(__file__).resolve().parents[2] / "docker/compose.yml"


def pinned_images():
    """Return the image of each compose service; a service starts at two spaces and names its image at four."""
    refs, service = {}, None
    for line in PINS.read_text().splitlines():
        if line.startswith("  ") and line[2:3] not in ("", " ", "#"):
            service = line.strip().rstrip(":")
        elif service and line.startswith("    image: "):
            refs[service] = line.split()[1]

    return refs


def profile(engine, line):
    """Return the pinned image and its version tag for the engine line, or nothing for the bundled SQLite."""
    if engine == "sqlite":
        if line:
            raise ValueError("SQLite uses the bundled runtime")

        return None, None

    refs = pinned_images()
    alias = (
        line
        or {"postgres": "postgres18", "mariadb": "mariadb123", "mysql": "mysql97", "sqlserver": "sqlserver2025"}[engine]
    )

    if alias not in refs or not alias.startswith(engine):
        raise ValueError(f"No {engine} image pin for {alias}")

    ref = refs[alias]
    tag = ref.split("@")[0].split(":")[-1].split("-")[0]

    return ref, tag


def server_settings(engine, password, schema):
    """Return the container environment of the engine and the command that succeeds once it accepts clients."""
    if engine == "postgres":
        return {"POSTGRES_PASSWORD": password, "POSTGRES_DB": schema}, ["pg_isready", "-h", "127.0.0.1", "-d", schema]

    if engine == "sqlserver":
        variables = {"ACCEPT_EULA": "Y", "MSSQL_PID": "Developer", "MSSQL_SA_PASSWORD": password}
        ready = [
            "sh",
            "-c",
            'client=/opt/mssql-tools18/bin/sqlcmd; test -x "$client" || client=/opt/mssql-tools/bin/sqlcmd; '
            'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" "$client" -C -S localhost -U sa -Q "SELECT 1"',
        ]

        return variables, ready

    prefix = engine.upper()
    variables = {prefix + "_ROOT_PASSWORD": password, prefix + "_DATABASE": schema, prefix + "_ROOT_HOST": "%"}
    client = "mariadb" if engine == "mariadb" else "mysql"
    ready = [
        "sh",
        "-c",
        f'MYSQL_PWD="${prefix}_ROOT_PASSWORD" {client} --protocol=TCP -h 127.0.0.1 -u root -D {schema} -e "SELECT 1"',
    ]

    return variables, ready


def wait_until_ready(container_id, ready, engine):
    """Wait until the readiness command succeeds; fail as soon as the container is no longer running."""
    while subprocess.run(
        ["docker", "exec", container_id, *ready], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL
    ).returncode:
        running = subprocess.run(
            ["docker", "inspect", "-f", "{{.State.Running}}", container_id], capture_output=True, text=True
        ).stdout.strip()

        if running != "true":
            raise RuntimeError(f"The {engine} container stopped before it accepted clients.")

        time.sleep(0.5)


@contextmanager
def database(engine, design_only, line=None, database_level=None, *, include_container=False):
    """Start a loopback-only container of the engine with a random password and yield its connection string.

    The container holds the consumer database and an empty target database; it is removed when the context ends.
    """

    if design_only or engine == "sqlite":
        yield None
        return

    if engine == "sqlserver" and (platform.system(), platform.machine()) not in {
        ("Linux", "x86_64"),
        ("Linux", "amd64"),
    }:
        raise ValueError("SQL Server qualification requires native x64 Linux.")

    if engine == "sqlserver" and os.environ.get("DOKA_SCIM_SQLSERVER_ACCEPT_EULA") != "Y":
        raise ValueError("SQL Server Developer requires DOKA_SCIM_SQLSERVER_ACCEPT_EULA=Y.")

    image, _ = profile(engine, line)
    port = {"postgres": 5432, "mariadb": 3306, "mysql": 3306, "sqlserver": 1433}[engine]
    password = "Db1!" + secrets.token_hex(18)
    name = "scim-package-" + uuid.uuid4().hex
    schema = "consumer"
    variables, ready = server_settings(engine, password, schema)
    command = ["docker", "run", "--rm", "--detach", "--name", name, "--publish", f"127.0.0.1::{port}"]
    for key in variables:
        command.extend(["--env", key])

    container_id = subprocess.check_output([*command, image], env={**os.environ, **variables}, text=True).strip()
    try:
        wait_until_ready(container_id, ready, engine)

        bound = subprocess.check_output(["docker", "port", container_id, str(port)], text=True).strip().split(":")[-1]
        receiver = "consumer_target"
        if engine == "postgres":
            create = ["createdb", "-U", "postgres", receiver]
            value = f"Host=127.0.0.1;Port={bound};Database={schema};Username=postgres;Password={password};Pooling=false"
        elif engine == "sqlserver":
            create = ready[:-1] + [ready[-1].replace("SELECT 1", "CREATE DATABASE consumer")]
            subprocess.run(["docker", "exec", container_id, *create], check=True, stdout=subprocess.DEVNULL)
            create = ready[:-1] + [ready[-1].replace("SELECT 1", "CREATE DATABASE consumer_target")]
            value = (
                f"Server=127.0.0.1,{bound};Database={schema};User Id=sa;Password={password};"
                "TrustServerCertificate=true;Pooling=false"
            )
        else:
            create = ready[:-1] + [ready[-1].replace("SELECT 1", "CREATE DATABASE consumer_target")]
            value = (
                f"Server=127.0.0.1;Port={bound};Database={schema};User Id=root;Password={password};"
                "AllowPublicKeyRetrieval=true;Pooling=false"
            )

        subprocess.run(["docker", "exec", container_id, *create], check=True, stdout=subprocess.DEVNULL)
        if engine == "sqlserver":
            for owned in (schema, receiver):
                sql = f"ALTER DATABASE [{owned}] SET COMPATIBILITY_LEVEL = {int(database_level)}"
                subprocess.run(
                    ["docker", "exec", container_id, *ready[:-1], ready[-1].replace("SELECT 1", sql)],
                    check=True,
                    stdout=subprocess.DEVNULL,
                )

        yield (value, container_id) if include_container else value
    finally:
        subprocess.run(["docker", "stop", container_id], check=True, stdout=subprocess.DEVNULL)
