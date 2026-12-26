---
id: D-043
status: accepted
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Which Unicode normalization the provider uses for prepared credentials and comparison keys"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-043 -- Normalize with pinned Unicode data and a bounded host route

## Context and Problem Statement

Password preparation under RFC 8265, user name keys, case folding and collation
all depend on Unicode data. The normalization of .NET can delegate to the
operating system (ICU or NLS) or run in invariant globalization mode. Its
results can therefore differ between hosts and Unicode versions. A verifier or
comparison key computed on one host must match the one computed on another.
Otherwise, stored passwords and uniqueness checks break after a move.

Which normalization does the provider use?

## Decision Drivers

- The same input produces the same prepared bytes and keys on every host and
  platform.
- Host normalization may be used only where it is proven equal to the pinned
  result.
- The accepted input space is not reduced to make normalization cheaper.

## Considered Options

- A pinned managed normalizer as default, with an opt-in host route for a
  bounded, verified input class
- The platform normalization of .NET only

## Decision Outcome

Chosen option: "A pinned managed normalizer as default, with an opt-in host
route for a bounded, verified input class", because it guarantees identical
results everywhere. A host may use its own normalization where that is proven
to give the same result.

The provisions of this decision are:

- The provider ships Unicode 18 data and a pinned managed normalizer, used by
  default for password preparation and comparison keys.
- A host can enable a qualified host normalization route for password
  preparation. It accepts only a narrow class of input that can be checked in
  one pass. The class is at most 128 UTF-16 units of printable ASCII with
  defined combining sequences. Every other input and unsuitable globalization
  mode uses the pinned managed normalizer.
- The selection preserves semantics: both routes give the same result for
  the inputs the host route accepts. A raw cap with a smaller accepted input
  space is not adopted.

### Consequences

- Good, because verifiers and keys stay stable across hosts, operating
  systems and .NET updates.
- Good, because the provider's Unicode version changes only with a deliberate
  update of the shipped data.
- Bad, because the package carries Unicode data and its own normalizer.
- Bad, because a Unicode data update can change keys of stored values and
  needs a rebuild of those keys.

### Confirmation

Checks already performed by the test suites:

- `ScimPasswordPreparationTests` returns the pinned NFC bytes with host
  normalization enabled. It declines sequences outside the host class and inputs
  longer than the host bound. It returns NFC bytes or declines for composable
  sequences inside the host class.

- Performed 2026-12-18 on Linux arm64 with SDK 10.0.405:
  `ScimPasswordPreparationTests` passes on Ubuntu 24.04 with ICU 74, on Azure
  Linux 3.0 with ICU 72, and in globalization invariant mode.

- The CI runs all tests of `Doka.Scim.Tests` on Linux x64. It runs
  `ScimPasswordPreparationTests` and `ScimNormalizationConformanceTests` on
  Windows x64 as well, with ICU and with NLS (`tests-unit.yml`).

Pending: the first passing CI run on Windows. The job exists, but it has not
run yet.

## Pros and Cons of the Options

### A pinned managed normalizer as default, with an opt-in host route for a bounded, verified input class

- Good, because results do not depend on the host.
- Bad, because the provider maintains its own Unicode data.

### The platform normalization of .NET only

- Good, because no Unicode data would ship with the package.
- Bad, because ICU, NLS and invariant mode can normalize differently, so the
  same password could yield different verifiers on different hosts.

## More Information

The comparison forms are recorded in
[D-031](D-031-compare-strings-by-unicode-rules-and-user-names-by-precis.md),
the password preparation in
[D-029](D-029-check-new-passwords-against-length-and-an-offline-blocklist.md).

### Re-evaluation Triggers

- .NET guarantees host-independent normalization at a pinned Unicode version.
- A new Unicode version changes the normalization of characters users send.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner on 2026-10-31 as the
  technical qualification path of the project specification; the qualification
  on real hosts is still pending.
- 2026-12-18: Host route qualified on Linux arm64 with ICU 72, ICU 74 and invariant mode.
- 2026-12-24: The provision says that the host route covers password
  preparation only.
- 2026-12-24: CI job for Windows with ICU and NLS added to the confirmation;
  its first run is pending.

### Implementation References

- [src/Doka.Scim/Credentials/ScimPasswordPreparation.cs](../../src/Doka.Scim/Credentials/ScimPasswordPreparation.cs)
- [src/Doka.Scim/Credentials/ScimPasswordHostNormalization.cs](../../src/Doka.Scim/Credentials/ScimPasswordHostNormalization.cs)
- [tests/Doka.Scim.Tests/Credentials/ScimPasswordPreparationTests.cs](../../tests/Doka.Scim.Tests/Credentials/ScimPasswordPreparationTests.cs)

### Sources

- [Globalization and ICU - .NET](https://learn.microsoft.com/en-us/dotnet/core/extensions/globalization-icu) (primary source; retrieved 2026-12-15). .NET used ICU on Unix and NLS on Windows, with behavioral differences between them, and supports a globalization invariant mode.
- [UAX #15, Unicode Normalization Forms](https://www.unicode.org/reports/tr15/) (primary source; retrieved 2026-12-15). NFC and its stability across versions.
