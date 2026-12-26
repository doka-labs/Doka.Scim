---
id: D-033
status: implemented
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Algorithm, parameters, storage, optional pepper and concurrency of password verifiers written through SCIM"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-033 -- Store structured Argon2id verifiers with an optional host pepper

## Context and Problem Statement

RFC 7643 says a password the provider holds locally SHOULD be hashed and must
never be returned.
[D-014](D-014-derive-argon2id-password-verifiers-with-bouncycastle.md) chooses
the Argon2id implementation. Still open are the target algorithm for all
engines, its parameters, and how verifiers are stored. It is also open whether a
host secret strengthens them. The same holds for several derivations that
compete for the memory one derivation needs. RFC 9106 gives recommended Argon2id
parameter sets; OWASP gives smaller sets for servers with less memory.

How does the provider derive, store and protect password verifiers?

## Decision Drivers

- One verifier format and one parameter policy for every database engine,
  without engine-specific server modules.
- Parameters that small servers with about 8 GB of memory can run, with
  stronger profiles available.
- A database dump alone should not be enough to test guesses when the host
  supplies a secret.
- Memory-hard derivations never exhaust the host under load.

## Considered Options

- Argon2id in the application with structured columns, a 19 MiB default and
  an optional HMAC-SHA256 pepper
- Engine-specific derivation inside the database server
- A stronger 64 MiB default profile
- PBKDF2-HMAC-SHA256 from the .NET base library

## Decision Outcome

Chosen option: "Argon2id in the application with structured columns, a 19 MiB
default and an optional HMAC-SHA256 pepper", because the same code writes the
same verifiers on every engine. The default fits small servers. A host can add
a secret and stronger parameters.

The provisions of this decision are:

- New and changed verifiers use Argon2id version 19 with one database-
  independent algorithm, input encoding, format and cost policy; the engine
  only stores the result. No user-defined function, plugin, SQLCLR or server
  runtime is required on the database server.
- The default profile is 19 MiB memory, two passes and one lane, a fresh
  16-byte CSPRNG salt per verifier and a full 32-byte tag. Hosts can configure
  other qualified profiles; earlier profiles stay readable as historical
  profiles, never weakened automatically.
- The verifier is stored as an EF complex type in structured columns. There is
  no second stored copy and no PHC string.
- When the host supplies a suitable key, the prepared password is first
  processed with HMAC-SHA256 (full 32-byte output) under that key, then
  derived with Argon2id. Without a key, the salted Argon2id verifier applies.
  The HMAC message is versioned and unambiguously encoded from a fixed
  purpose, the construction version, the stable trusted protection context and
  the full prepared password. The context is per tenant and source by default.
  A host can bind a key to a wider context, per tenant or per installation. All
  sources under one context then share the loss or exposure of its key. New
  operative keys are 32 bytes of random material; independently generated keys
  are the reference, a qualified derivation from a context is equivalent.
- A derivation runs before the write transaction, after the request has passed
  authorization, its preconditions and the password policy. A repeated
  transaction reuses its verifier. When the inputs of the policy changed in the
  meantime, the transaction checks the policy again. When they no longer match
  the derivation, the write answers HTTP 503.
- One derivation runs at a time per host by default; a further attempt
  receives an immediate HTTP 503 while capacity is occupied. Bounded waiting
  can be configured. Capacity is released only after a derivation actually
  ended, also when its caller was cancelled.

### Consequences

- Good, because verifiers are portable between engines and never need
  database administration rights.
- Good, because with a pepper a leaked database alone does not allow offline
  guessing.
- Good, because a burst of password writes cannot allocate unbounded memory.
- Good, because no database lock is held while a password is derived.
- Bad, because 19 MiB with two passes and one lane is below both RFC 9106
  recommendations. These are 2 GiB, and 64 MiB with three passes and four lanes.
  It equals the OWASP minimum. Hosts with the resources should configure a
  stronger profile.
- Bad, because concurrent password writes beyond one derivation receive
  HTTP 503 until the host allows waiting.

### Confirmation

Checks already performed by the test suites:

- `ScimArgon2IdTests` checks the implementation against the RFC 9106 test
  vector.
- `ScimCredentialSpecification` stores an Argon2id verifier while keeping the
  password out of rows and journal. It uses a different salt for the same
  password in another source. It stores no verifier when the grant is revoked
  during the derivation.
- `ScimCredentialTests` verifies historic verifiers after a pepper rotation. It
  refuses a verifier of another source after the exact pepper lookup. It refuses
  a corrupt recorded cost without a pepper lookup. It length-delimits context
  and password in the HMAC message and separates tenant and source contexts. It
  rejects a second derivation with HTTP 503 while one runs and keeps the
  capacity until a cancelled derivation finished. It redacts host derivation
  errors.
- `ScimPasswordPepperTests` binds a key without a context to the tenant and
  source, and shares a key across the sources of a chosen context.
- `ScimCredentialSpecification` also derives outside the transaction, derives
  nothing for a refused request, and reuses the verifier when the transaction
  is repeated.

## Pros and Cons of the Options

### Argon2id in the application with structured columns, a 19 MiB default and an optional HMAC-SHA256 pepper

- Good, because it is engine-independent and host-strengthenable.
- Bad, because the application process carries the memory cost of each
  derivation.

### Engine-specific derivation inside the database server

- Good, because the application would not spend memory on derivations.
- Bad, because it requires server modules that many hosts cannot install, and
  each engine would need its own qualified implementation.

### A stronger 64 MiB default profile

- Good, because each guess would cost more.
- Bad, because small servers would run out of memory or time under ordinary
  provisioning load, which a default must not risk.

### PBKDF2-HMAC-SHA256 from the .NET base library

`Rfc2898DeriveBytes.Pbkdf2` ships with .NET. NIST SP 800-63B names PBKDF2 as a
suitable key derivation function for stored passwords. OWASP recommends it with
HMAC-SHA256 where FIPS 140 compliance is required.

- Good, because it needs no third-party library and is available in
  FIPS-validated cryptographic modules.
- Good, because its cost is CPU time only, so concurrent derivations need no
  memory budget.
- Bad, because PBKDF2 is not memory-hard, so attackers with GPUs or ASICs test
  guesses far more cheaply than against Argon2id at a comparable server cost.

## More Information

Which passwords are accepted is recorded in
[D-029](D-029-check-new-passwords-against-length-and-an-offline-blocklist.md).
An earlier direction to derive verifiers inside MariaDB was withdrawn before
implementation in favor of the database-independent path.

### Re-evaluation Triggers

- Typical host hardware allows a stronger default profile.
- A vulnerability or new guidance affects Argon2id or HMAC-SHA256.
- The production password equality index needs a different verifier layout.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner as closed decisions of the project
  specification: The decisions were accepted at these times. Argon2id as target,
  the structured model and the pepper mode were accepted before implementation,
  and the salt and tag widths on 2026-10-31. The 19 MiB profile followed on
  2026-10-31. It replaced an earlier 64 MiB qualification default that remains
  readable as a historical profile. The busy behavior was accepted on
  2026-11-03.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-18: Wording of the options made project-centered; the decision is
  unchanged.
- 2026-12-24: The verifier type is public with a read-only property, and no
  adapter produces a PHC string. The text now says so.
- 2026-12-24: PUT and PATCH derive before their transaction, as create already
  did. A pepper key without a context is bound to the tenant and source.

### Implementation References

- [src/Doka.EntityFrameworkCore.Scim/Credentials/ScimPasswordProfile.cs](../../src/Doka.EntityFrameworkCore.Scim/Credentials/ScimPasswordProfile.cs)
- [src/Doka.EntityFrameworkCore.Scim/Credentials/ScimCredentialProcessor.cs](../../src/Doka.EntityFrameworkCore.Scim/Credentials/ScimCredentialProcessor.cs)
- [src/Doka.EntityFrameworkCore.Scim/Credentials/ScimKdfCapacity.cs](../../src/Doka.EntityFrameworkCore.Scim/Credentials/ScimKdfCapacity.cs)
- [src/Doka.EntityFrameworkCore.Scim/Credentials/IScimPasswordPepper.cs](../../src/Doka.EntityFrameworkCore.Scim/Credentials/IScimPasswordPepper.cs)
- [tests/Doka.EntityFrameworkCore.Scim.Tests/Credentials/ScimCredentialTests.cs](../../tests/Doka.EntityFrameworkCore.Scim.Tests/Credentials/ScimCredentialTests.cs)

### Sources

- [RFC 9106, Argon2 Memory-Hard Function for Password Hashing and Proof-of-Work Applications](https://www.rfc-editor.org/rfc/rfc9106.html) (primary source; retrieved 2026-12-15). Argon2id version 19, recommended options of 2 GiB and of 64 MiB with t=3 and p=4.
- [OWASP Password Storage Cheat Sheet](https://cheatsheetseries.owasp.org/cheatsheets/Password_Storage_Cheat_Sheet.html) (primary source; retrieved 2026-12-15). Argon2id with 19 MiB, two iterations and one degree of parallelism as minimum configuration.
- [RFC 2104, HMAC: Keyed-Hashing for Message Authentication](https://www.rfc-editor.org/rfc/rfc2104.html) (primary source; retrieved 2026-12-15). HMAC construction.
