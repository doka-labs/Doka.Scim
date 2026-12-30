# Support and qualification

## Product baseline

Every package targets `net10.0`. The host runs ASP.NET Core 10.0.16 or later;
[D-006](decisions/D-006-rely-on-kestrel-for-slow-request-bodies.md) gives the
reason. The provider does not check the running version.

The table lists the direct dependencies that a package brings into the
application. Each version is the lowest accepted one; the packages set no
upper bound of their own.

| Package | Direct dependencies |
| --- | --- |
| `Doka.Scim` | none |
| `Doka.Scim.Protocol` | `Doka.Scim`; `Microsoft.IdentityModel.JsonWebTokens` 8.23.0; `Microsoft.Bcl.Cryptography`, `Microsoft.AspNetCore.DataProtection.Abstractions`, `Microsoft.Extensions.DependencyInjection.Abstractions`, `Microsoft.Extensions.Logging.Abstractions` and `Microsoft.Extensions.Options` 10.0.16 |
| `Doka.AspNetCore.Scim` | `Doka.Scim.Protocol`; the shared framework `Microsoft.AspNetCore.App` |
| `Doka.Scim.Testing` | `Doka.AspNetCore.Scim`; the shared framework `Microsoft.AspNetCore.App` |
| `Doka.EntityFrameworkCore.Scim` | `Doka.Scim.Protocol`; `Microsoft.EntityFrameworkCore.Relational` 10.0.16; `Doka.EntityFrameworkCore.Graph` 10.1.0; `Doka.Tabular` 1.2.0; `BouncyCastle.Cryptography` 2.7.0 |
| `Doka.EntityFrameworkCore.Scim.MySql` | `Doka.EntityFrameworkCore.Scim`; `Doka.EntityFrameworkCore.MySql` 10.7.3; `Doka.EntityFrameworkCore.Graph.MySql` 10.1.0 |
| `Doka.EntityFrameworkCore.Scim.PostgreSql` | `Doka.EntityFrameworkCore.Scim`; `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4; `Doka.EntityFrameworkCore.Graph.Postgres` 10.1.0 |
| `Doka.EntityFrameworkCore.Scim.Sqlite` | `Doka.EntityFrameworkCore.Scim`; `Microsoft.EntityFrameworkCore.Sqlite` 10.0.16; `Doka.EntityFrameworkCore.Graph.Sqlite` 10.1.0 |
| `Doka.EntityFrameworkCore.Scim.SqlServer` | `Doka.EntityFrameworkCore.Scim`; `Microsoft.EntityFrameworkCore.SqlServer` 10.0.16; `Doka.EntityFrameworkCore.Graph.SqlServer` 10.1.0 |

All packages of this repository share one version.

## Framework release lines

| Line | Branch | Framework | Versions | Status |
| --- | --- | --- | --- | --- |
| main | `main` | .NET 10, EF Core 10 (generally available) | `10.x`, stable and pre-release | active |

## Platform matrix

| Component | Supported | Tested in CI |
| --- | --- | --- |
| .NET 10 | yes | yes, SDK 10.0.405 |
| Linux on x64 | yes | yes, `ubuntu-26.04` |
| Other operating systems and architectures | not qualified | password preparation and Unicode normalization on `windows-2025` only |
| MariaDB 10.11, 11.4, 11.8 and 12.3 | yes | yes, each version |
| MySQL 8.4 and 9.7 | yes | yes, each version |
| PostgreSQL 15, 16, 17, 18 and 19 | yes | yes, each version |
| SQLite 3.46.1 or later, file and in-memory | yes | yes, with the native library of the EF Core package; [Choose the native SQLite library](guides/database-adapters.md#choose-the-native-sqlite-library) names its version and the rules for another build |
| SQL Server 2019 at compatibility level 150 | yes | yes |
| SQL Server 2022 at compatibility levels 150 and 160 | yes | yes, each pair of database level and EF Core level |
| SQL Server 2025 at compatibility levels 150, 160 and 170 | yes | yes, each pair of database level and EF Core level |
| HTTP/1.1 and HTTP/2 on Kestrel | yes | yes |
| HTTP/3 | not qualified | no |
| Trimming and native AOT | not qualified | no |

On SQL Server, the EF Core compatibility level must not exceed the level of the
database. [Check the compatibility level](guides/database-adapters.md#check-the-compatibility-level)
shows how a host reads both.

`docker/compose.yml` pins the exact image of every database server.

## Maintenance

Only the latest release receives fixes.

## Test ownership

| Area | Test project | Runs in |
| --- | --- | --- |
| Schemas, attributes, text preparation, device values | `tests/Doka.Scim.Tests` | CI, `tests-unit.yml` |
| Parsing, filters, PATCH, Bulk planning, security events | `tests/Doka.Scim.Protocol.Tests` | CI, `tests-unit.yml` |
| HTTP provider, channels, workers and hosting checks | `tests/Doka.AspNetCore.Scim.Tests` | CI, `tests-unit.yml`, on SQLite |
| EF Core model and store without a database server | `tests/Doka.EntityFrameworkCore.Scim.Tests` | CI, `tests-unit.yml` |
| RFC statement catalog and its test references | `tests/Doka.Scim.Conformance.Tests` | CI, `tests-unit.yml` |
| Store behavior shared by every database | `tests/Doka.EntityFrameworkCore.Scim.Specification` | inside each database test project below |
| MariaDB and MySQL | `tests/Doka.EntityFrameworkCore.Scim.MySql.Tests` | CI, `tests-mysql.yml`, one job per version |
| PostgreSQL | `tests/Doka.EntityFrameworkCore.Scim.PostgreSql.Tests` | CI, `tests-postgres.yml`, one job per version |
| SQLite | `tests/Doka.EntityFrameworkCore.Scim.Sqlite.Tests` | CI, `tests-sqlite.yml` |
| SQL Server | `tests/Doka.EntityFrameworkCore.Scim.SqlServer.Tests` | CI, `tests-sqlserver.yml`, sharded jobs per pair of levels |
| Packed packages in a separate host per database adapter, a client of the Protocol package and the README examples | `eng/package-consumer` | CI, `pack.yml` |
| External SCIM testers against the reference host | `eng/external-testers` | CI, `conformance.yml`; it reports results and is no required check. [External SCIM testers](reference/external-testers.md) explains the checks that do not pass |

The CI runs for every pull request that is ready for review, once a week on
`main` and on request. A draft skips it until it is marked ready. A pull request
that changes only documentation skips the jobs above.

## Required behavioral coverage

Tests cover these areas on every database of the platform matrix, unless a case
names the engine it belongs to:

| Area | Implementation | Tests, for example |
| --- | --- | --- |
| Creation, replacement, PATCH, deletion and versions of resources | `Provisioning` and `Patch` of `Doka.Scim.Protocol`; `Provisioning` of the store | `EfScimStoreSpecification`, `ScimIdentityJourneyTests` |
| Search, filters, sorting, index pages and cursors | `Search` and `Filters` of `Doka.Scim.Protocol`; `Queries` and `Cursors` of the store | `ScimSearchHttpTests`, `ScimLiveCursorSpecification` |
| Group memberships, including nested groups | `Memberships` of the store | `ScimMembershipSpecification` |
| Concurrent writes, rollback and commits without a confirmed outcome | `Provisioning` of the store | `EfScimStoreSpecification` |
| Bulk requests | `Bulk` of `Doka.Scim.Protocol` | `ScimBulkJourneyTests`, `ScimCircularBulkSpecification` |
| Asynchronous requests | `Async` of `Doka.Scim.Protocol` and of the store | `ScimAsyncOperationSpecification`, `ScimAsyncJourneyTests` |
| Security events | `Events` of `Doka.Scim.Protocol` and of the store | `ScimPushOrderingSpecification`, `ScimSetDeliveryTests` |
| Target deliveries with recovery | `Delivery` and `Recovery` of the store | `ScimTargetDeliverySpecification` |
| Account projections, local overrides and administrative recovery | `Accounts` and `Profiles` of the store | `ScimAccountProjectionSpecification`, `ScimAccountRuleSpecification` |
| Change journal and its retention | `Journal` of the store | `ScimJournalSpecification` |
| REST and file channels | `Rest` of `Doka.AspNetCore.Scim`; `Imports` of `Doka.Scim.Protocol` and of the store | `ScimRestEndpointTests`, `ScimFileChannelSpecification` |
| Device credentials, voucher transfers and endpoint services | `Devices` and `EndpointServices` of the store | `ScimDeviceCredentialTests`, `ScimFdoDeliverySpecification`, `ScimEndpointAccessTests` |
| Migrations with the optional SafeMigrations packages | the table model of the store | `ScimSafeMigrationsSpecification` on every engine |

The store is `Doka.EntityFrameworkCore.Scim`. Classes that end in
`Specification` run on every database, the others on SQLite.

The [RFC conformance view](conformance/README.md) links each statement of the
implemented standards to its tests.

`.github/coverage-policy.json` sets the thresholds of the coverage gate:

| Assembly | Minimum line coverage | Minimum branch coverage |
| --- | --- | --- |
| `Doka.Scim` | 93 % | 82 % |
| `Doka.Scim.Protocol` | 95 % | 86 % |
| `Doka.Scim.Testing` | 98 % | 98 % |
| `Doka.AspNetCore.Scim` | 96 % | 88 % |
| `Doka.EntityFrameworkCore.Scim` | 95 % | 80 % |
| `Doka.EntityFrameworkCore.Scim.MySql` | 91 % | 75 % |
| `Doka.EntityFrameworkCore.Scim.PostgreSql` | 93 % | 98 % |
| `Doka.EntityFrameworkCore.Scim.Sqlite` | 90 % | 98 % |
| `Doka.EntityFrameworkCore.Scim.SqlServer` | 89 % | 88 % |

Security-relevant and rule-heavy classes have thresholds of their own:

| Class | Minimum line coverage | Minimum branch coverage |
| --- | --- | --- |
| `PrecisIdentifier` | 98 % | 83 % |
| `PrecisNormalizer` | 98 % | 98 % |
| `ScimPasswordBlocklist` | 94 % | 91 % |
| `ScimPasswordPreparation` | 98 % | 97 % |
| `ScimBulkAdmission` | 98 % | 98 % |
| `ScimSetCodec` | 98 % | 91 % |
| `ScimSetGcm` | 98 % | 93 % |
| `ScimBulkReferences` | 96 % | 84 % |
| `ScimBulkRequest` | 96 % | 96 % |
| `ScimDiscoveryAccess` | 98 % | 98 % |
| `ScimFilterBinder` | 87 % | 76 % |
| `ScimFilterEvaluator` | 93 % | 80 % |
| `ScimReferenceComparison` | 93 % | 86 % |
| `ScimTemporalComparison` | 98 % | 98 % |
| `ScimPatchApplicator` | 98 % | 86 % |
| `ScimPatchOwners` | 98 % | 92 % |
| `ScimPatchParser` | 97 % | 95 % |
| `ScimPatchPathResolver` | 95 % | 92 % |
| `ScimFieldWriteAuthorization` | 98 % | 95 % |
| `ScimPatchSelectorAuthorization` | 87 % | 83 % |
| `ScimJsonInput` | 93 % | 96 % |
| `ScimPasswordCandidateAdmission` | 94 % | 82 % |
| `ScimSearchCursors` | 95 % | 85 % |
| `ScimRequestPath` | 98 % | 84 % |
| `ScimCredentialProcessor` | 91 % | 84 % |
| `ScimDeviceCredentialStore` | 94 % | 80 % |
| `ScimDeviceGrants` | 98 % | 89 % |
| `ScimUniquePolicy` | 98 % | 85 % |

## Performance evidence

`benchmarks/Doka.Scim.Benchmarks` measures the heap allocations of awaiting
methods that return `Task` or `ValueTask`. The measurements are no gate, and no
workflow runs them. The [database adapter guide](guides/database-adapters.md)
states the measured costs of cursor pages and group writes next to the setting
they concern.

## Local verification levels

| Level | Command | Covers |
| --- | --- | --- |
| Build | `dotnet build Doka.Scim.slnx --configuration Release` | compilation, analyzers and the public API files |
| Core | `dotnet test --project tests/Doka.Scim.Tests --configuration Release` | schemas, attributes and text rules |
| Without a server | the core command for each project of `tests-unit.yml` and for the SQLite project | protocol, HTTP provider and store on SQLite |
| Database | the core command for each remaining database project, once per version | the server versions of the platform matrix; needs Docker |
| Packages | `python3 eng/package-consumer/qualify.py` | packs the repository and runs a separate host with the packages on SQLite; `--engine` with `mariadb`, `mysql`, `postgres` or `sqlserver` uses a container |
| Protocol package | `python3 eng/package-consumer/protocol.py` | packs the repository, runs a client that needs neither ASP.NET Core nor EF Core and builds the README examples |
| Scripts | `eng/python-checks/run.sh` | the Python scripts; needs Python 3.13 or later and Node.js |

The full qualification is every level, with every version of each database and,
on SQL Server, every pair of compatibility levels.
These variables select the version:

| Variable | Values | Default |
| --- | --- | --- |
| `DOKA_SCIM_MYSQL_TARGET` | `mariadb1011`, `mariadb114`, `mariadb118`, `mariadb123`, `mysql84`, `mysql97` | `mariadb123` |
| `DOKA_SCIM_POSTGRESQL_TARGET` | `postgres15`, `postgres16`, `postgres17`, `postgres18`, `postgres19` | `postgres18` |
| `DOKA_SCIM_SQLSERVER_TARGET` | `sqlserver2019`, `sqlserver2022`, `sqlserver2025` | `sqlserver2025` |
| `DOKA_SCIM_SQLSERVER_LINE` | a database level and an EF Core level, for example `160/150`, or `all` for every pair of the target | the highest pair of the target, `170/170` for SQL Server 2025 |

The SQL Server cases with a database run only on native Linux x64 and only with
`DOKA_SCIM_SQLSERVER_ACCEPT_EULA=Y`, which accepts the license of the container
image. Elsewhere they are skipped.

## Evidence boundaries

- The CI runs on Linux on x64. On Windows it runs only the tests of password
  preparation and Unicode normalization, with ICU and with NLS. The platforms
  macOS and arm64 are not exercised in CI.
- The database jobs cover the pinned server versions, not other patch versions
  or managed cloud variants.
- The Entra and Okta behavior is tested with the documented request forms, not
  against a real tenant
  ([D-027](decisions/D-027-limit-client-conventions-to-named-profiles-and-agreements.md)).
- Some cases apply to one engine only and are skipped on the others with a
  reason. A passed job therefore does not mean that every case ran there.
- Coverage shows which lines ran, not that every result was checked.
- The external testers cover the reference host, not the host of an
  application.

## Adding or updating support

Run the steps in this order.

### Change the version

Change the version in `Directory.Packages.props`, or the image tag and digest in
`docker/compose.yml`. For a new database version, also add its service name to
the matrix of the workflow of that database.

### Restore the lock files

```sh
dotnet restore Doka.Scim.slnx --force-evaluate
```

The command ends without an error, and `git diff` shows only the lock entries
of the changed packages.

### Run the affected tests

Run the database project of the change with the matching selection variable, for
example:

```sh
DOKA_SCIM_POSTGRESQL_TARGET=postgres19 dotnet test \
  --project tests/Doka.EntityFrameworkCore.Scim.PostgreSql.Tests \
  --configuration Release
```

The summary reports no failed test.

### Update this document

Change the product baseline for a package dependency and the platform matrix for
a platform.
