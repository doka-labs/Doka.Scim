---
id: D-014
status: implemented
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Which library derives the Argon2id password verifiers the store keeps"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-014 -- Derive Argon2id password verifiers with BouncyCastle

## Context and Problem Statement

The store keeps password verifiers for users whose source supplies a password,
derived with Argon2id as specified in RFC 9106. The base class library of
.NET 10 offers PBKDF2 (`Rfc2898DeriveBytes`) but no Argon2 function; the
reference assemblies of .NET 10.0.8 contain no Argon2 type. The standards of
[D-051](D-051-apply-the-current-doka-engineering-standards.md) require a
recorded decision for every third-party runtime dependency.

Which library derives the Argon2id verifiers?

## Decision Drivers

- The derivation follows RFC 9106 exactly, including the secret and associated
  data parameters.
- The dependency is maintained, permissively licensed and free of known
  vulnerabilities.
- Consumers of the store never depend on types of the library.
- The library can be replaced without changing stored verifiers.

## Considered Options

- BouncyCastle.Cryptography behind the store's own interface
- An implementation of Argon2id in the store
- A dedicated Argon2 package

## Decision Outcome

Chosen option: "BouncyCastle.Cryptography behind the store's own interface",
because it provides a maintained RFC 9106 implementation and the interface keeps
it replaceable.

### Consequences

- Good, because the store relies on a widely used, maintained implementation
  instead of its own cryptographic code.
- Good, because only the internal `ScimArgon2id` class touches the library and
  the public API exposes none of its types.
- Bad, because the runtime package adds a third-party dependency with its own
  release cadence that the repository audits on every restore.

### Confirmation

- Performed 2026-12-15: package metadata of BouncyCastle.Cryptography 2.7.0 on
  nuget.org declares the license expression MIT; `dotnet package list
  --vulnerable --include-transitive` reports no vulnerable package in any
  project.
- Performed 2026-12-15: no `Org.BouncyCastle` type appears outside the global
  imports and the internal credential implementation.
- Performed by the test suite: `ScimArgon2IdTests` derives the RFC 9106
  section 5.3 test vector, including secret and associated data, and expects
  the published tag.

## Pros and Cons of the Options

### BouncyCastle.Cryptography behind the store's own interface

- Good, because it implements Argon2id with all RFC 9106 parameters.
- Good, because the license is MIT.
- Bad, because the package is large compared to the single function used.

### An implementation of Argon2id in the store

- Good, because it removes the dependency.
- Bad, because the store would own and review cryptographic code itself.

### A dedicated Argon2 package

Smaller NuGet packages provide only Argon2, either as managed code or as a
binding to the native libsodium or reference implementation.

- Good, because the dependency is limited to the one function the store
  needs.
- Bad, because these projects have far fewer maintainers and less security
  review than BouncyCastle, which is a long-standing cryptography library.
- Bad, because native bindings ship platform-specific binaries for every
  runtime the hosts use, and some expose only part of the RFC 9106
  parameters.

## More Information

`IScimPasswordCryptography` is the boundary: `ScimArgon2id` implements it with
`Argon2BytesGenerator` and `Argon2Parameters` of the library. The version is
pinned through central package management, the lock files and locked restore.
NuGetAudit checks it on every restore.

### Re-evaluation Triggers

- .NET adds an Argon2 function to the base class library.
- A vulnerability is published for the used version.
- The license of the package changes.

### Decision History

- 2026-12-15: Decision recorded with status proposed.
- 2026-12-17: Status changed from proposed to accepted.
- 2026-12-17: Accepted by Dominic Kalkbrenner in the review of the decision records.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-24: RFC 9106 is listed as a source, and the context links D-051 for
  the standards.

### Implementation References

- [Password cryptography boundary](../../src/Doka.EntityFrameworkCore.Scim/Credentials/IScimPasswordCryptography.cs)
- [Argon2id implementation](../../src/Doka.EntityFrameworkCore.Scim/Credentials/ScimArgon2id.cs)
- [Central package versions](../../Directory.Packages.props)
- [RFC 9106 test vector](../../tests/Doka.EntityFrameworkCore.Scim.Tests/Credentials/ScimArgon2IdTests.cs)

### Sources

- [RFC 9106, Argon2 Memory-Hard Function for Password Hashing and Proof-of-Work Applications](https://www.rfc-editor.org/rfc/rfc9106.html) (primary source; retrieved 2026-12-15). Argon2id and its test vector.
- [BouncyCastle.Cryptography 2.7.0 package metadata](https://api.nuget.org/v3-flatcontainer/bouncycastle.cryptography/2.7.0/bouncycastle.cryptography.nuspec) (primary source; retrieved 2026-12-15)
