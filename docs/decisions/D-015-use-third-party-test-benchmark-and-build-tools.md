---
id: D-015
status: implemented
date: 2026-12-26
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Which third-party packages and tools the repository uses for tests, benchmarks, build-time annotations and code checks"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-015 -- Use third-party test, benchmark and build tools

## Context and Problem Statement

The standards of [D-051](D-051-apply-the-current-doka-engineering-standards.md)
require a recorded decision for third-party packages. The base class library,
ASP.NET Core, official Microsoft packages and vendor SDKs are exempt.
Beyond the runtime dependency of
[D-014](D-014-derive-argon2id-password-verifiers-with-bouncycastle.md), the
repository uses third-party packages only in tests, benchmarks, code checks and
as build-time annotations. None of them ships with the provider packages. The
external SCIM testers run isolated in containers. The
[testing guide](../guides/testing.md#review-the-third-party-tools) lists their
versions and licenses.

Which third-party packages and tools does the repository use outside the
runtime, and on which terms?

## Decision Drivers

- Tests run against the real engines of every supported database line.
- Packages are permissively licensed, maintained and free of known
  vulnerabilities.
- No tool reaches consumers of the provider packages.
- Versions are pinned and audited like runtime packages.

## Considered Options

- Tests on real engines with pinned third-party tools
- Only Microsoft test tooling, with databases started outside the tests

## Decision Outcome

Chosen option: "Tests on real engines with pinned third-party tools", because
these tools reach no shipped package.

The provisions of this decision are:

- xunit v3 and Testcontainers run the tests, and coverlet collects their
  coverage. ReportGenerator turns it into a local HTML report.
- BenchmarkDotNet runs the benchmarks.
- JetBrains.Annotations marks usage for the analyzer.
- ruff and pyright check the Python scripts.

### Consequences

- Good, because each test assembly of a server database starts its own server
  from a pinned engine image. It gives every test case its own database. A later
  case of the same test class may reuse that database after it was cleaned.
  Apart from a running container engine no setup is needed; SQLite tests need no
  container.
- Good, because none of the packages becomes a dependency of a provider package.
  Test and benchmark projects are not packed, and the annotations are referenced
  with `PrivateAssets="all"`.
- Bad, because the tests of MariaDB, MySQL, PostgreSQL and SQL Server need a
  running container engine.
- Bad, because each tool follows its own release cadence and needs the same
  audit as runtime packages.

### Confirmation

- Performed 2026-12-15: package metadata on nuget.org declares these license
  expressions. Apache-2.0: xunit.v3 4.0.3 and xunit.runner.visualstudio 4.0.1.
  MIT: Testcontainers 4.17.0, coverlet.MTP 10.1.1, BenchmarkDotNet 0.15.8 and
  JetBrains.Annotations 2026.2.0.
- Performed 2026-12-24: the package metadata declares ReportGenerator 5.6.3
  Apache-2.0, ruff 0.17.8 MIT and pyright 1.1.414 MIT.
- Performed 2026-12-24: the OSV database lists no vulnerability for these three
  versions. Their official pages mention no telemetry; that is not proof.
- Performed 2026-12-15: `dotnet package list --vulnerable --include-transitive`
  reports no vulnerable package in any project.
- Performed 2026-12-15: the official documentation and repository pages of
  each tool mention no telemetry or usage data collection. The source code of
  the tools was not audited; the absence of a statement is not proof.
- Performed 2026-12-15: only `src` sets `IsPackable` to true; test and
  benchmark projects keep the repository default false.

## Pros and Cons of the Options

### Tests on real engines with pinned third-party tools

- Good, because the database suites run identically on a workstation and in CI.
- Good, because the licenses are MIT or Apache-2.0.
- Bad, because the tools add transitive packages to the test projects.

### Only Microsoft test tooling, with databases started outside the tests

- Good, because it adds no third-party test package.
- Bad, because every engine and version line would need its own manual setup,
  and parallel suites could not isolate their databases.

## More Information

- xunit.v3, xunit.v3.assert, xunit.v3.extensibility.core and
  xunit.runner.visualstudio run every test project.
- Testcontainers.MariaDb, Testcontainers.MySql, Testcontainers.PostgreSql and
  Testcontainers.MsSql start the engines of the database suites from images
  pinned by digest.
- coverlet.MTP collects coverage only when the coverlet switch is given.
- BenchmarkDotNet runs the benchmark project.
- JetBrains.Annotations marks usage for the analyzer at build time.
- `dotnet-tools.json` pins ReportGenerator. The
  [testing guide](../guides/testing.md#create-a-local-coverage-report) shows its
  use. CI does not need it.
- ruff and pyright check the Python scripts of the repository.
  `eng/python-checks` pins both.

All NuGet package versions are pinned through central package management, the
lock files and locked restore, and NuGetAudit checks them on every restore.
FsCheck.Xunit.v3 was listed in the central package versions without any project
reference and was removed from the list on 2026-12-15.

### Re-evaluation Triggers

- A tool changes its license or starts collecting telemetry.
- A vulnerability is published for a used version.
- The repository needs an engine that Testcontainers cannot start.

### Decision History

- 2026-12-15: Decision recorded with status proposed.
- 2026-12-17: Status changed from proposed to accepted.
- 2026-12-17: Accepted by Dominic Kalkbrenner in the review of the decision records.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-24: The provisions name every tool, among them ReportGenerator, ruff
  and pyright, and the options are renamed to match.
- 2026-12-24: ReportGenerator is updated to 5.6.3, and the testing guide
  describes the local coverage report.
- 2026-12-26: The consequence about the container engine names the server
  databases, because the SQLite tests need none.

### Implementation References

- [Central package versions](../../Directory.Packages.props)
- [Shared test project settings](../../tests/Directory.Build.props)
- [Benchmark project settings](../../benchmarks/Directory.Build.props)

### Sources

- [ReportGenerator 5.6.3 package metadata](https://api.nuget.org/v3-flatcontainer/dotnet-reportgenerator-globaltool/5.6.3/dotnet-reportgenerator-globaltool.nuspec) (primary source; retrieved 2026-12-24)
- [ruff 0.17.8 package metadata](https://pypi.org/pypi/ruff/0.17.8/json) (primary source; retrieved 2026-12-24)
- [pyright 1.1.414 package metadata](https://registry.npmjs.org/pyright/1.1.414) (primary source; retrieved 2026-12-24)
- [OSV vulnerability database](https://osv.dev/) (primary source; retrieved 2026-12-24)
- [ReportGenerator repository](https://github.com/danielpalme/ReportGenerator) (primary source; retrieved 2026-12-24)
- [ruff documentation](https://docs.astral.sh/ruff/faq/) (primary source; retrieved 2026-12-24)
- [pyright repository](https://github.com/microsoft/pyright) (primary source; retrieved 2026-12-24)
- [Testcontainers for .NET custom configuration](https://dotnet.testcontainers.org/custom_configuration/) (primary source; retrieved 2026-12-15)
- [BenchmarkDotNet repository](https://github.com/dotnet/BenchmarkDotNet) (primary source; retrieved 2026-12-15)
- [xUnit.net](https://xunit.net/) (primary source; retrieved 2026-12-15)
- [coverlet repository](https://github.com/coverlet-coverage/coverlet) (primary source; retrieved 2026-12-15)
- [xunit.v3 4.0.3 package metadata](https://api.nuget.org/v3-flatcontainer/xunit.v3/4.0.3/xunit.v3.nuspec) (primary source; retrieved 2026-12-15)
- [Testcontainers 4.17.0 package metadata](https://api.nuget.org/v3-flatcontainer/testcontainers/4.17.0/testcontainers.nuspec) (primary source; retrieved 2026-12-15)
- [coverlet.MTP 10.1.1 package metadata](https://api.nuget.org/v3-flatcontainer/coverlet.mtp/10.1.1/coverlet.mtp.nuspec) (primary source; retrieved 2026-12-15)
- [BenchmarkDotNet 0.15.8 package metadata](https://api.nuget.org/v3-flatcontainer/benchmarkdotnet/0.15.8/benchmarkdotnet.nuspec) (primary source; retrieved 2026-12-15)
- [JetBrains.Annotations 2026.2.0 package metadata](https://api.nuget.org/v3-flatcontainer/jetbrains.annotations/2026.2.0/jetbrains.annotations.nuspec) (primary source; retrieved 2026-12-15)
