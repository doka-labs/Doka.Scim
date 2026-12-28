"""Start one loopback-only, pinned server for the package-consumer migration test.

Why Python: it serves the package-consumer scripts, which run outside the repository's MSBuild graph.
"""

import os
import platform
import secrets
import subprocess
import time
import uuid
from collections.abc import Generator, Sequence
from contextlib import contextmanager
from dataclasses import dataclass
from pathlib import Path

PINS = Path(__file__).resolve().parents[2] / "docker/compose.yml"

DEFAULT_LINES = {
    "postgres": "postgres18",
    "mariadb": "mariadb123",
    "mysql": "mysql97",
    "sqlserver": "sqlserver2025",
}

CONSUMER_DATABASE = "consumer"
TARGET_DATABASE = "consumer_target"


@dataclass(frozen=True)
class ServerImage:
    """A pinned container image and the server version of its tag."""

    reference: str
    version: str


@dataclass(frozen=True)
class DatabaseConnections:
    """The connection strings of the consumer database and of the empty target database on one server."""

    consumer: str
    target: str


@dataclass(frozen=True)
class ServerSetup:
    """The way an engine is started, probed, prepared and addressed.

    ready is the command inside the container that succeeds once the server accepts clients; the preparation commands
    then create the databases. address ends directly before the published port.
    """

    port: int
    environment: dict[str, str]
    ready: list[str]
    preparation: list[list[str]]
    address: str
    credentials: str

    def connection(self, port: str, database: str) -> str:
        """Return the connection string of a database behind the published port."""
        return f"{self.address}{port};Database={database};{self.credentials};Pooling=false"


def pinned_images() -> dict[str, str]:
    """Return the image of each compose service; a service starts at two spaces and names its image at four."""
    refs: dict[str, str] = {}
    service: str | None = None
    for line in PINS.read_text().splitlines():
        if line.startswith("  ") and line[2:3] not in ("", " ", "#"):
            service = line.strip().rstrip(":")
        elif service and line.startswith("    image: "):
            refs[service] = line.split()[1]

    return refs


def server_image(engine: str, line: str | None) -> ServerImage | None:
    """Return the pinned image of the engine line, or nothing for the bundled SQLite."""
    if engine == "sqlite":
        if line:
            raise ValueError("SQLite uses the bundled runtime")

        return None

    refs = pinned_images()
    alias = line or DEFAULT_LINES[engine]
    if alias not in refs or not alias.startswith(engine):
        raise ValueError(f"No {engine} image pin for {alias}")

    reference = refs[alias]

    return ServerImage(reference, reference.split("@")[0].split(":")[-1].split("-")[0])


def postgres_setup(password: str) -> ServerSetup:
    """Return the setup of a PostgreSQL server."""
    return ServerSetup(
        port=5432,
        environment={"POSTGRES_PASSWORD": password, "POSTGRES_DB": CONSUMER_DATABASE},
        ready=["pg_isready", "-h", "127.0.0.1", "-d", CONSUMER_DATABASE],
        preparation=[["createdb", "-U", "postgres", TARGET_DATABASE]],
        address="Host=127.0.0.1;Port=",
        credentials=f"Username=postgres;Password={password}",
    )


def sqlserver_command(sql: str) -> list[str]:
    """Return the container command that executes SQL as sa with the client of either tools version."""
    return [
        "sh",
        "-c",
        'client=/opt/mssql-tools18/bin/sqlcmd; test -x "$client" || client=/opt/mssql-tools/bin/sqlcmd; '
        f'SQLCMDPASSWORD="$MSSQL_SA_PASSWORD" "$client" -C -S localhost -U sa -Q "{sql}"',
    ]


def sqlserver_setup(password: str, database_level: int | None) -> ServerSetup:
    """Return the setup of a SQL Server whose databases have the given compatibility level."""
    if database_level is None:
        raise ValueError("SQL Server requires a database compatibility level.")

    databases = (CONSUMER_DATABASE, TARGET_DATABASE)

    return ServerSetup(
        port=1433,
        environment={"ACCEPT_EULA": "Y", "MSSQL_PID": "Developer", "MSSQL_SA_PASSWORD": password},
        ready=sqlserver_command("SELECT 1"),
        preparation=[
            *(sqlserver_command(f"CREATE DATABASE {name}") for name in databases),
            *(
                sqlserver_command(f"ALTER DATABASE [{name}] SET COMPATIBILITY_LEVEL = {database_level}")
                for name in databases
            ),
        ],
        address="Server=127.0.0.1,",
        credentials=f"User Id=sa;Password={password};TrustServerCertificate=true",
    )


def mysql_command(engine: str, sql: str) -> list[str]:
    """Return the container command that executes SQL as root in the consumer database of MariaDB or MySQL."""
    login = f'MYSQL_PWD="${engine.upper()}_ROOT_PASSWORD" {engine} --protocol=TCP -h 127.0.0.1 -u root'

    return ["sh", "-c", f'{login} -D {CONSUMER_DATABASE} -e "{sql}"']


def mysql_setup(engine: str, password: str) -> ServerSetup:
    """Return the setup of a MariaDB or MySQL server whose databases use the character set that the store requires."""
    prefix = engine.upper()

    return ServerSetup(
        port=3306,
        environment={
            f"{prefix}_ROOT_PASSWORD": password,
            f"{prefix}_DATABASE": CONSUMER_DATABASE,
            f"{prefix}_ROOT_HOST": "%",
        },
        ready=mysql_command(engine, "SELECT 1"),
        preparation=[
            mysql_command(engine, f"ALTER DATABASE {CONSUMER_DATABASE} CHARACTER SET utf8mb4"),
            mysql_command(engine, f"CREATE DATABASE {TARGET_DATABASE} CHARACTER SET utf8mb4"),
        ],
        address="Server=127.0.0.1;Port=",
        credentials=f"User Id=root;Password={password};AllowPublicKeyRetrieval=true",
    )


def server_setup(engine: str, password: str, database_level: int | None) -> ServerSetup:
    """Return the setup of the engine; the compatibility level applies only to SQL Server."""
    if engine == "postgres":
        return postgres_setup(password)

    if engine == "sqlserver":
        return sqlserver_setup(password, database_level)

    return mysql_setup(engine, password)


def check_sqlserver_host() -> None:
    """Check that this machine can run SQL Server and that its license terms are accepted."""
    if (platform.system(), platform.machine()) not in {("Linux", "x86_64"), ("Linux", "amd64")}:
        raise ValueError("SQL Server qualification requires native x64 Linux.")

    if os.environ.get("DOKA_SCIM_SQLSERVER_ACCEPT_EULA") != "Y":
        raise ValueError("SQL Server Developer requires DOKA_SCIM_SQLSERVER_ACCEPT_EULA=Y.")


def start_container(image: ServerImage, setup: ServerSetup) -> str:
    """Start a detached container that publishes the server port only on loopback and return its ID."""
    name = "scim-package-" + uuid.uuid4().hex
    command = ["docker", "run", "--rm", "--detach", "--name", name, "--publish", f"127.0.0.1::{setup.port}"]

    # WHY: Docker reads the values from the environment, so the password does not appear in a command line.
    for key in setup.environment:
        command.extend(["--env", key])

    environment = {**os.environ, **setup.environment}

    return subprocess.check_output([*command, image.reference], env=environment, text=True).strip()


def execute(container_id: str, command: Sequence[str]) -> None:
    """Run a command inside the container and fail on a non-zero exit."""
    subprocess.run(["docker", "exec", container_id, *command], check=True, stdout=subprocess.DEVNULL)


def wait_until_ready(container_id: str, ready: Sequence[str], engine: str) -> None:
    """Wait until the readiness command succeeds; fail as soon as the container is no longer running."""
    while subprocess.run(
        ["docker", "exec", container_id, *ready], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, check=False
    ).returncode:
        running = subprocess.run(
            ["docker", "inspect", "-f", "{{.State.Running}}", container_id],
            capture_output=True,
            text=True,
            check=False,
        ).stdout.strip()

        if running != "true":
            raise RuntimeError(f"The {engine} container stopped before it accepted clients.")

        time.sleep(0.5)


def published_port(container_id: str, port: int) -> str:
    """Return the loopback port on which Docker published the server port."""
    address = subprocess.check_output(["docker", "port", container_id, str(port)], text=True)

    return address.strip().split(":")[-1]


@contextmanager
def database(
    engine: str, line: str | None = None, *, database_level: int | None = None
) -> Generator[DatabaseConnections | None]:
    """Start a loopback-only container of the engine with a random password and yield its connection strings.

    The container holds the consumer database and an empty target database; it is removed when the context ends.
    SQLite needs no server and yields nothing. SQL Server requires the compatibility level of its databases.
    """
    if engine == "sqlserver":
        check_sqlserver_host()

    image = server_image(engine, line)
    if image is None:
        yield None

        return

    setup = server_setup(engine, "Db1!" + secrets.token_hex(18), database_level)
    container_id = start_container(image, setup)
    try:
        wait_until_ready(container_id, setup.ready, engine)
        port = published_port(container_id, setup.port)
        for command in setup.preparation:
            execute(container_id, command)

        yield DatabaseConnections(
            consumer=setup.connection(port, CONSUMER_DATABASE), target=setup.connection(port, TARGET_DATABASE)
        )
    finally:
        subprocess.run(["docker", "stop", container_id], check=True, stdout=subprocess.DEVNULL)
