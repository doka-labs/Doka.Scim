# Contributing

General contribution rules are in the [Doka Labs contributing guide](https://github.com/doka-labs/.github/blob/main/CONTRIBUTING.md).
This file adds what applies to Doka.Scim only.

## Prerequisites

- The .NET SDK that `global.json` pins.
- Docker, for the MariaDB, MySQL, PostgreSQL and SQL Server tests. Testcontainers
  starts and removes the servers itself. SQL Server needs an x64 host.
- Python 3.13 or later and Node.js, for the checks of the Python scripts.

## Build

```sh
dotnet restore Doka.Scim.slnx --locked-mode
dotnet build Doka.Scim.slnx --configuration Release --no-restore
```

The build treats warnings as errors and ends with `0 Warning(s)` and
`0 Error(s)`.

## Tests

Each test project runs in its own process:

```sh
dotnet test --project tests/Doka.Scim.Protocol.Tests --configuration Release --no-build
```

The database tests run against one service of `docker/compose.yml`, selected
with an environment variable:

```sh
DOKA_SCIM_MYSQL_TARGET=mysql84 dotnet test --project tests/Doka.EntityFrameworkCore.Scim.MySql.Tests --configuration Release --no-build
DOKA_SCIM_POSTGRESQL_TARGET=postgres17 dotnet test --project tests/Doka.EntityFrameworkCore.Scim.PostgreSql.Tests --configuration Release --no-build
```

The SQL Server tests also need `DOKA_SCIM_SQLSERVER_ACCEPT_EULA=Y`, with which
you accept the license terms of the SQL Server Developer edition.
[Test ownership](docs/support-and-qualification.md#test-ownership) lists every
project, and
[local verification levels](docs/support-and-qualification.md#local-verification-levels)
list the commands from a quick check to the full run.

## Clean up and inspect the code

A change of C# code runs through these steps before a pull request, in this
order. CI does not run steps 2 to 4, so run them locally. Steps 2 and 3 use the
JetBrains command line tools with `Doka.Scim.sln.DotSettings`, which holds the
cleanup profile `Doka-Rider-Cleanup`. Install the tools into a directory of your
own, not globally and not in `dotnet-tools.json`:

```sh
dotnet tool install JetBrains.ReSharper.GlobalTools --version 2026.3.1 --tool-path ~/.local/share/doka-jb
```

1. Build the solution as under [Build](#build).
2. Run the cleanup twice. The second run must change nothing more; read the
   changes with `git diff`.

   ```sh
   ~/.local/share/doka-jb/jb cleanupcode Doka.Scim.slnx --profile=Doka-Rider-Cleanup \
     --settings=Doka.Scim.sln.DotSettings '--exclude=**/*.md;**/Migrations/**' \
     '--disable-settings-layers=GlobalAll;GlobalPerProduct;SolutionPersonal;ProjectPersonal'
   ```

   Markdown files and generated migrations are left out. The last option keeps
   your personal settings out of the result.
3. Run the inspection. The report must list no finding up to `SUGGESTION`.

   ```sh
   ~/.local/share/doka-jb/jb inspectcode Doka.Scim.slnx --severity=SUGGESTION --format=Text \
     --output=artifacts/inspect.txt --settings=Doka.Scim.sln.DotSettings '--exclude=**/Migrations/**' \
     '--disable-settings-layers=GlobalAll;GlobalPerProduct;SolutionPersonal;ProjectPersonal'
   ```

4. Check the file layout.

   ```sh
   dotnet run --project eng/file-layout
   ```

   It checks the C# files of the projects under `src` only: one type per file,
   the names and parents of partial files, imports in `Imports.cs` and one
   `[PublicAPI]` annotation per public type. The rules fit product code; tests,
   samples and benchmarks are not checked. The run must end with `0 errors.`;
   each error names its file.
5. Build again, run the affected [tests](#tests) and then the checks under
   [Required engineering gates](#required-engineering-gates).

## Required engineering gates

The required check `required / Required` judges the jobs of
`.github/workflows/ci.yml` in this table; `dependency-review / Review` is
required as well and runs only on GitHub. The commands reproduce the checks
from the repository root.

| Gate | Local command |
| --- | --- |
| Code style | `dotnet format Doka.Scim.slnx style --severity warn --verify-no-changes --no-restore` and `dotnet format Doka.Scim.slnx style --diagnostics IDE0005 --severity hidden --verify-no-changes --no-restore` |
| Python | `eng/python-checks/run.sh` |
| Tests | the commands under [Tests](#tests), one per project and database target, as the `.github/workflows/tests-*.yml` workflows list them |
| Coverage | run every test command with `--results-directory coverage -- --coverlet`, then from a checkout of `doka-labs/workflows`: `python3 -I tools/coverage/coverage.py --reports /path/to/Doka.Scim/coverage --policy /path/to/Doka.Scim/.github/coverage-policy.json --release-policy /path/to/Doka.Scim/.github/release-policy.json` |
| Decision records | `docker run --rm --network none --volume "${PWD}:/work:ro" ghcr.io/kdominic89/madr-check@sha256:9a43142724a448422d145a1695ff6adbbb7a9fab665a70c2c62b37ed727ab854 validate --profile doka docs/decisions` |
| Architecture document | after the restore under [Build](#build): `docker run --rm --network none --volume "${PWD}:${PWD}:ro" --volume "${HOME}/.nuget/packages:${HOME}/.nuget/packages:ro" --workdir "${PWD}" ghcr.io/kdominic89/as-built-dotnet@sha256:88bbc7c38b970c9100a648435a6a383044885f0ea81ebef22d3cf98736e99ffd check docs/architecture.md`; with `write` instead of `check` and a writable mount of the checkout, it updates the blocks it owns |
| Release policy | from a checkout of `doka-labs/workflows` next to this one: `python3 -E -s -m tools.release_lines check --root ../Doka.Scim --line refs/heads/main` |
| Workflow lint | `actionlint` and `zizmor --offline --persona=regular .github/workflows` |
| Pack | `dotnet pack src/<package>/<package>.csproj --configuration Release --output artifacts/packages` for each of the nine projects under `src/`, then `dotnet tool restore` and `python3 eng/package-consumer/qualify.py --feed artifacts/packages --package-version <version>` |
| Package check | runs only in CI |

The external SCIM testers run in CI and are not part of the required check. Their
job fails when a check does not pass and is not a
[known deviation](docs/reference/external-testers.md).
[Test the application against an isolated host](docs/guides/testing.md#run-the-external-conformance-testers)
describes how to run them locally.

## Product rules

- A change must keep every implemented RFC statement fulfilled. A convention
  that an RFC does not allow belongs in a named profile or agreement
  ([D-027](docs/decisions/D-027-limit-client-conventions-to-named-profiles-and-agreements.md)).
- The pages under `docs/conformance/` are generated from the JSON files under
  `conformance/`. Change the JSON file, run
  `tests/Doka.Scim.Conformance.Tests` with `DOKA_SCIM_WRITE_CONFORMANCE=1` to
  generate the pages, and commit both.
- Each review in these files holds a digest of its statement and tests. When a
  change alters one of them, the conformance tests name the statement and the new
  digest. Read the RFC lines, the statement and its tests again before you record
  the date and the digest
  ([D-059](docs/decisions/D-059-count-a-statement-as-covered-only-when-a-test-proves-it.md)).
- `Doka.Scim` and `Doka.Scim.Protocol` stay free of ASP.NET Core hosting and of
  EF Core.
- A change of the public API updates `PublicAPI.Unshipped.txt` of its project
  in the same pull request. The pull request of a release moves the entries to
  `PublicAPI.Shipped.txt`.
- A change of the code that changes a block `as-built` owns in
  `docs/architecture.md` updates the document with `as-built write` in the same
  pull request.
- Database behavior is tested through the shared cases in
  `tests/Doka.EntityFrameworkCore.Scim.Specification`, so that it holds on
  every supported database.
