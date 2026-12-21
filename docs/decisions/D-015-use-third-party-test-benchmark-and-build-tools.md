---
id: D-015
status: implemented
date: 2026-12-17
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Which third-party packages the repository uses for tests, benchmarks and build-time annotations"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-015 -- Use third-party test, benchmark and build tools

## Context and Problem Statement

The engineering standards require a recorded decision for every third-party
package outside the base class library, ASP.NET Core, official Microsoft
packages and official vendor SDKs. Beyond the runtime dependency of
[D-014](D-014-derive-argon2id-password-verifiers-with-bouncycastle.md), the
repository uses third-party packages only in tests, benchmarks and as
build-time annotations; none of them ships with the provider packages.

Which third-party packages does the repository use outside the runtime, and on
which terms?

## Decision Drivers

- Tests run against the real engines of every supported database line.
- Packages are permissively licensed, maintained and free of known
  vulnerabilities.
- No tool reaches consumers of the provider packages.
- Versions are pinned and audited like runtime packages.

## Considered Options

- xunit v3, Testcontainers, coverlet, BenchmarkDotNet and JetBrains.Annotations
- Only Microsoft test tooling, with databases started outside the tests

## Decision Outcome

Chosen option: "xunit v3, Testcontainers, coverlet, BenchmarkDotNet and
JetBrains.Annotations", because they cover tests against real engines, coverage,
measurements and analyzer annotations without reaching the shipped packages.

### Consequences

- Good, because each test assembly starts its own server from a pinned engine
  image and gives every test case its own database, which a later case of the
  same test class may reuse after it was cleaned. Apart from a running
  container engine no setup is needed; SQLite tests need no container.
- Good, because none of the packages becomes a dependency of a provider
  package: test and benchmark projects are not packed, and the annotations are
  referenced with `PrivateAssets="all"`.
- Bad, because database tests need a running container engine.
- Bad, because five more packages follow their own release cadence and need the
  same audit as runtime packages.

### Confirmation

- Performed 2026-12-15: package metadata on nuget.org declares the license
  expressions xunit.v3 4.0.3 and xunit.runner.visualstudio 4.0.1 Apache-2.0,
  Testcontainers 4.17.0 MIT, coverlet.MTP 10.1.1 MIT, BenchmarkDotNet 0.15.8
  MIT and JetBrains.Annotations 2026.2.0 MIT.
- Performed 2026-12-15: `dotnet package list --vulnerable --include-transitive`
  reports no vulnerable package in any project.
- Performed 2026-12-15: the official documentation and repository pages of
  each tool mention no telemetry or usage data collection. The source code of
  the tools was not audited; the absence of a statement is not proof.
- Performed 2026-12-15: only `src` sets `IsPackable` to true; test and
  benchmark projects keep the repository default false.

## Pros and Cons of the Options

### xunit v3, Testcontainers, coverlet, BenchmarkDotNet and JetBrains.Annotations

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

All versions are pinned through central package management, the lock files and
locked restore, and NuGetAudit checks them on every restore. FsCheck.Xunit.v3
was listed in the central package versions without any project reference and
was removed from the list on 2026-12-15.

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

### Implementation References

- [Central package versions](../../Directory.Packages.props)
- [Shared test project settings](../../tests/Directory.Build.props)
- [Benchmark project settings](../../benchmarks/Directory.Build.props)

### Sources

- [Testcontainers for .NET custom configuration](https://dotnet.testcontainers.org/custom_configuration/) (primary source; retrieved 2026-12-15)
- [BenchmarkDotNet repository](https://github.com/dotnet/BenchmarkDotNet) (primary source; retrieved 2026-12-15)
- [xUnit.net](https://xunit.net/) (primary source; retrieved 2026-12-15)
- [coverlet repository](https://github.com/coverlet-coverage/coverlet) (primary source; retrieved 2026-12-15)
- [xunit.v3 4.0.3 package metadata](https://api.nuget.org/v3-flatcontainer/xunit.v3/4.0.3/xunit.v3.nuspec) (primary source; retrieved 2026-12-15)
- [Testcontainers 4.17.0 package metadata](https://api.nuget.org/v3-flatcontainer/testcontainers/4.17.0/testcontainers.nuspec) (primary source; retrieved 2026-12-15)
- [coverlet.MTP 10.1.1 package metadata](https://api.nuget.org/v3-flatcontainer/coverlet.mtp/10.1.1/coverlet.mtp.nuspec) (primary source; retrieved 2026-12-15)
- [BenchmarkDotNet 0.15.8 package metadata](https://api.nuget.org/v3-flatcontainer/benchmarkdotnet/0.15.8/benchmarkdotnet.nuspec) (primary source; retrieved 2026-12-15)
- [JetBrains.Annotations 2026.2.0 package metadata](https://api.nuget.org/v3-flatcontainer/jetbrains.annotations/2026.2.0/jetbrains.annotations.nuspec) (primary source; retrieved 2026-12-15)
