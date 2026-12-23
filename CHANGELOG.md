# Changelog

All notable changes to this project are documented in this file. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions follow the rules in [Versioning](VERSIONING.md).

## [Unreleased]

### Added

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

[Unreleased]: https://github.com/doka-labs/Doka.Scim/commits/main
