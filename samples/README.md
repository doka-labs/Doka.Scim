# Samples

## Prerequisites

- The .NET SDK that `global.json` pins, for the two .NET projects.
- Docker, for the playground and for the test that runs the account sample.
- A MariaDB database for the account sample and the reference host. The
  [database images](../docker/README.md) contain a server for local use.

The samples use synthetic data. They reference the projects of this
repository, not the packages.

## Example catalog

| Sample | Shows | Needs | Run |
| --- | --- | --- | --- |
| [`Doka.Scim.Accounts`](Doka.Scim.Accounts/README.md) | users that become local accounts, groups that grant a right, file imports, a second database in the same transaction, durable delivery and custom resources | Docker | `dotnet test --project tests/Doka.EntityFrameworkCore.Scim.MySql.Tests -c Release --filter-class '*AccountQuickstartTests'` |
| [`Doka.Scim.Playground`](Doka.Scim.Playground/README.md) | a ready server with a private CA and a test token, for an external SCIM client or tester | Docker only | `docker compose -f samples/Doka.Scim.Playground/compose.yml up --build` |
| [`Doka.Scim.ReferenceHost`](Doka.Scim.ReferenceHost/README.md) | a complete host with JWT validation, one channel per client, field rights, REST, asynchronous requests and security events | Docker, the EF tool, Python 3.13 and OpenSSL 3 | `python3 samples/Doka.Scim.ReferenceHost/Docker/run.py` |
