# Changelog

All notable changes to this project are documented in this file. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow the rules in [Versioning](VERSIONING.md).

## [Unreleased]

## [10.0.0-rc.2] - 2026-12-28

### Added

- The SCIM model works with the optional
  `Doka.EntityFrameworkCore.SafeMigrations` packages on every supported database
  ([guide](docs/guides/database-adapters.md#generate-the-migration-with-safemigrations)).

### Changed

- `Doka.EntityFrameworkCore.Scim.MySql` requires
  `Doka.EntityFrameworkCore.MySql` 10.7.3 or later.
- On MariaDB and MySQL, the database must have the default character set
  `utf8mb4`. The SCIM tables no longer declare it themselves
  ([D-063](docs/decisions/D-063-require-a-utf8mb4-database-on-mariadb-and-mysql.md)).
- On MariaDB and MySQL, the store writes the `IdOrderPrefix` column itself; it
  is no longer a generated column. There is no upgrade for a database created
  with 10.0.0-rc.1 on these servers.

### Fixed

- An encrypted Security Event Token whose `apu` or `apv` header is `null` is
  rejected as invalid instead of failing with a `NullReferenceException`.

## [10.0.0-rc.1] - 2026-12-27

### Added

- `Doka.Scim` describes the resource types, schemas and attributes of RFC 7643,
  the Device and EndpointApp types of RFC 9944 and the application's own types
  ([guide](docs/guides/custom-resource-types.md)).
- `Doka.Scim.Protocol` parses and validates resources, filters, PATCH and Bulk
  requests and Security Event Tokens without a web server.
- `Doka.AspNetCore.Scim` serves SCIM 2.0 below an ASP.NET Core route group:
  discovery, resources, search, PATCH, Bulk and `/Me`
  ([configuration](docs/reference/configuration.md)).
- `AddScimChannels` configures each client as a channel with its own
  operations, field rights, ranks and versions
  ([D-054](docs/decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md)).
- `Doka.EntityFrameworkCore.Scim` stores resources, nested group membership,
  change history and delivery state in the DbContext of the application.
- `Doka.EntityFrameworkCore.Scim.MySql`, `.PostgreSql`, `.Sqlite` and
  `.SqlServer` connect the store to MariaDB and MySQL, PostgreSQL, SQLite and
  SQL Server ([guide](docs/guides/database-adapters.md)).
- `IScimResourceService` applies the same operations for a caller inside the
  application, without HTTP ([guide](docs/guides/without-http-provider.md)).
- `IScimResourceMapping` and the account projection write the application's own
  data in the SCIM transaction and turn group membership into rights
  ([guide](docs/guides/account-links.md)).
- `ScimFileChannel` runs the records of CSV and JSON files as SCIM operations
  ([guide](docs/guides/file-channel.md)).
- `MapScimRest` serves users and groups in the format of a customer
  ([guide](docs/guides/rest-channel.md)).
- `ScimCompatibilityProfile` offers the conventions of Microsoft Entra ID and
  Okta per channel ([Entra guide](docs/guides/entra-profile.md)).
- `MapScimProvider` also serves Device and EndpointApp resources of RFC 9944,
  cursor pagination of RFC 9865, asynchronous requests of RFC 9967 and the
  polling of Security Event Tokens; workers push the tokens to receivers
  ([guide](docs/guides/set-push.md)).
- `Doka.Scim.Testing` runs application assertions against an isolated host
  ([guide](docs/guides/testing.md)).
- The [conformance view](docs/conformance/README.md) lists each statement of the
  implemented RFCs with its state and tests, and [External SCIM
  testers](docs/reference/external-testers.md) explains each check of four other
  projects that does not pass.
- Every package carries a build provenance and an SBOM attestation
  ([verify a release](docs/security/release-verification.md)).

[Unreleased]: https://github.com/doka-labs/Doka.Scim/compare/v10.0.0-rc.2...HEAD
[10.0.0-rc.2]: https://github.com/doka-labs/Doka.Scim/releases/tag/v10.0.0-rc.2
[10.0.0-rc.1]: https://github.com/doka-labs/Doka.Scim/releases/tag/v10.0.0-rc.1
