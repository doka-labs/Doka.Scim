# Database images

## Images

`compose.yml` pins the image of every database service by tag and digest. The
MariaDB, MySQL and PostgreSQL services use the digest of the multi-platform
index. SQL Server images exist for amd64 only.

| Service | Image | Used by |
| --- | --- | --- |
| `mariadb1011` | `mariadb:10.11.20` | `Doka.EntityFrameworkCore.Scim.MySql.Tests` |
| `mariadb114` | `mariadb:11.4.14` | `Doka.EntityFrameworkCore.Scim.MySql.Tests` |
| `mariadb118` | `mariadb:11.8.10` | `Doka.EntityFrameworkCore.Scim.MySql.Tests` |
| `mariadb123` | `mariadb:12.3.4` | `Doka.EntityFrameworkCore.Scim.MySql.Tests` |
| `mysql84` | `mysql:8.4.13` | `Doka.EntityFrameworkCore.Scim.MySql.Tests` |
| `mysql97` | `mysql:9.7.4` | `Doka.EntityFrameworkCore.Scim.MySql.Tests` |
| `postgres15` | `postgres:15.20-bookworm` | `Doka.EntityFrameworkCore.Scim.PostgreSql.Tests` |
| `postgres16` | `postgres:16.16-bookworm` | `Doka.EntityFrameworkCore.Scim.PostgreSql.Tests` |
| `postgres17` | `postgres:17.12-bookworm` | `Doka.EntityFrameworkCore.Scim.PostgreSql.Tests` |
| `postgres18` | `postgres:18.7-bookworm` | `Doka.EntityFrameworkCore.Scim.PostgreSql.Tests` |
| `postgres19` | `postgres:19.0-bookworm` | `Doka.EntityFrameworkCore.Scim.PostgreSql.Tests` |
| `sqlserver2019` | `mcr.microsoft.com/mssql/server:2019-CU32-GDR14-ubuntu-20.04` | `Doka.EntityFrameworkCore.Scim.SqlServer.Tests` on an x64 host |
| `sqlserver2022` | `mcr.microsoft.com/mssql/server:2022-CU28-GDR1-ubuntu-22.04` | `Doka.EntityFrameworkCore.Scim.SqlServer.Tests` on an x64 host |
| `sqlserver2025` | `mcr.microsoft.com/mssql/server:2025-CU11-GDR1-ubuntu-24.04` | `Doka.EntityFrameworkCore.Scim.SqlServer.Tests` on an x64 host |

This folder holds the database images only. The images of the external SCIM
testers are pinned in [eng/external-testers](../eng/external-testers/README.md),
and those of the reference host in
[its container files](../samples/Doka.Scim.ReferenceHost/Docker/host/compose.yml).

## How tests use the images

The database tests read the `image:` of their service from `compose.yml`.
`DOKA_SCIM_MYSQL_TARGET`, `DOKA_SCIM_POSTGRESQL_TARGET` and
`DOKA_SCIM_SQLSERVER_TARGET` select a service by its name. Testcontainers
starts the server from the pinned image and removes it when the run ends. The
tests never use the services that you start with Compose.

## Update an image

Change the tag and the digest of the service in the same commit as the test
changes that the new version needs. Dependabot proposes patches within an
engine line every month. This command prints the current digest of a tag, with
`<image>:<tag>` taken from the `image:` line up to the `@`:

```sh
docker buildx imagetools inspect <image>:<tag> --format '{{json .Manifest.Digest}}'
```

Expected: the digest in quotes, `"sha256:..."`. Without the quotes it is the
value after `@` in the `image:` line.

## Run a database locally

Start one server by its service name and wait until it is healthy:

```sh
docker compose -f docker/compose.yml up -d --wait mariadb123
```

Expected: `Container doka-scim-mariadb123-1 Healthy`. An `up` without a service
name starts every server. The SQL Server services start only with
`DOKA_SCIM_SQLSERVER_ACCEPT_EULA=Y`, with which you accept the license terms of
the SQL Server Developer edition.

## Connect from an IDE

| Service | Host and port | Database | User | Password |
| --- | --- | --- | --- | --- |
| `mariadb1011` | `127.0.0.1:35011` | `scim` | `scim` | `scim-local` |
| `mariadb114` | `127.0.0.1:35114` | `scim` | `scim` | `scim-local` |
| `mariadb118` | `127.0.0.1:35118` | `scim` | `scim` | `scim-local` |
| `mariadb123` | `127.0.0.1:35123` | `scim` | `scim` | `scim-local` |
| `mysql84` | `127.0.0.1:35084` | `scim` | `scim` | `scim-local` |
| `mysql97` | `127.0.0.1:35097` | `scim` | `scim` | `scim-local` |
| `postgres15` | `127.0.0.1:55415` | `scim` | `scim` | `scim-local` |
| `postgres16` | `127.0.0.1:55416` | `scim` | `scim` | `scim-local` |
| `postgres17` | `127.0.0.1:55417` | `scim` | `scim` | `scim-local` |
| `postgres18` | `127.0.0.1:55418` | `scim` | `scim` | `scim-local` |
| `postgres19` | `127.0.0.1:55419` | `scim` | `scim` | `scim-local` |
| `sqlserver2019` | `127.0.0.1:51419` | `master` | `sa` | `Scim-local-1` |
| `sqlserver2022` | `127.0.0.1:51422` | `master` | `sa` | `Scim-local-1` |
| `sqlserver2025` | `127.0.0.1:51425` | `master` | `sa` | `Scim-local-1` |

The MariaDB and MySQL servers also accept the user `root` with the password
`scim-local-root`. These are local defaults. `DOKA_SCIM_DEV_DATABASE`,
`DOKA_SCIM_DEV_USER`, `DOKA_SCIM_DEV_PASSWORD`, `DOKA_SCIM_DEV_ROOT_PASSWORD`
and `DOKA_SCIM_DEV_SQLSERVER_PASSWORD` override them. Each port has a variable
with the service name in capitals, for example `DOKA_SCIM_DEV_MARIADB123_PORT`.

## Stop and clean up

This command stops the servers and keeps their data:

```sh
docker compose -f docker/compose.yml down
```

This command deletes the data of all services as well:

```sh
docker compose -f docker/compose.yml down --volumes
```
