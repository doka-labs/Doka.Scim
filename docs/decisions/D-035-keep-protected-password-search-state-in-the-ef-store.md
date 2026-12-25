---
id: D-035
status: accepted
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Where the state for password equality searches lives, how its keys are generated and protected, and what it may leak"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-035 -- Keep protected password search state in the EF store

## Context and Problem Statement

A password equality filter
([D-032](D-032-gate-password-equality-searches-by-grant-and-candidate-budgets.md))
cannot scan salted, memory-hard verifiers of every user per request. It needs
search state that maps a prepared candidate to matching users without storing a
password equality tag anyone could read. That state is not built, and its
construction is not decided. An earlier direction to compute inside the database
server was withdrawn. The state therefore has to live in the ordinary EF storage
of every supported engine.

Where does that state live, how are its keys created and protected, and what
may an observer of the storage learn from it?

## Decision Drivers

- No database server module and no broad verifier or resource scans.
- No visible password equality tags in rows.
- Keys never appear in clear in storage.
- What an observer of rows and writes learns is bounded and stated in
  advance.

## Considered Options

- Provider-maintained protected search state in the existing EF store with
  generated, host-wrapped keys and a bounded leakage model
- A keyed equality tag per user
- Verifier scan within the candidate budget
- No password equality search

## Decision Outcome

Chosen option: "Provider-maintained protected search state in the existing EF
store with generated, host-wrapped keys and a bounded leakage model", because
it keeps the comparison inside the provider's storage on every engine. It also
fixes in advance what the storage may reveal.

The provisions of this decision are:

- The provider may maintain protected technical search state for password
  searches in the existing EF storage, inside normal EF persistence.
- The provider generates the operative random keys it needs and stores them
  only wrapped by a host protection adapter in the EF model. The shipped
  adapter uses ASP.NET Core Data Protection under the host's configuration;
  a host can register its own qualified adapter. A key envelope is bound to
  its tenant and source. A key that is missing while stored values depend on it
  is not replaced; the operation answers HTTP 503.
- Observable sizes of the private state depend only on qualified public
  capacity data, never on secret labels, search sets or stash occupancy.
- A named technical maintenance event and its time may be visible. Further
  secret-dependent patterns, such as no-match, first or repeated writes, rows,
  blocks or versions, stay hidden.
- The visible maintenance event is leakage of the whole product. It comes on top
  of what a construction guarantees for its index alone, so such a guarantee
  does not describe the product.
- These bounds cover the stored rows and the writes to them. Database logs,
  backups and a running server are separate limits that they do not cover.
- The concrete construction is not decided yet. This includes its leakage model
  in detail, the key and state format, concurrency and restore. It also includes
  the composition with complete filters, NOT, count, sort and pagination. All of
  it must be qualified on all five engines and three integrations before the
  comparison is enabled.

### Consequences

- Good, because the comparison will need no server-side extension on any
  engine.
- Good, because the limits on leakage are fixed before the construction is
  chosen.
- Bad, because password equality searches are not available: the search state is
  not built and its construction is not decided.
- Bad, because the provider has to maintain an extra persistent structure and
  its keys next to the verifiers.

### Confirmation

Checks already performed by the test suites:

- `ScimIndexKeyEnvelopeSpecification` keeps the envelope table under the
  configured prefix. It refuses to stage an envelope outside a create session.
  It refuses to open or rewrap an envelope under the binding of another source.
  It keeps the revision and envelope when the caller's transaction rolls back.
- `ScimManufacturerSpecification` and `ScimMemberCarrierSpecification` delete the
  key row, receive HTTP 503 while values depend on it, and find no new key.
- `ScimIndexKeyProtectionTests` covers the Data Protection adapter for the
  envelopes.

Pending: the search state construction and the qualification of its leakage
bounds; no test can confirm the size and activity provisions before the
construction exists.

Deferred: the comparison that this state serves is deferred, as
[D-032](D-032-gate-password-equality-searches-by-grant-and-candidate-budgets.md)
records.

## Pros and Cons of the Options

### Provider-maintained protected search state in the existing EF store with generated, host-wrapped keys and a bounded leakage model

- Good, because the storage model stays the one the host already migrates and
  backs up.
- Good, because an observer of rows and writes learns only what the leakage
  model states in advance.
- Bad, because the construction is complex and still has to be qualified.

### A keyed equality tag per user

Each user row stores an HMAC of the prepared password under a host key. An
equality filter computes the same HMAC for the candidate and looks it up in an
index.

- Good, because a search is one indexed lookup and the construction is simple
  and well understood.
- Bad, because equal passwords produce equal tags, so anyone who can read the
  rows sees which users share a password, without knowing the key.
- Bad, because a leaked key turns every tag into a fast, unsalted offline
  guessing target that bypasses the memory-hard verifiers.

### Verifier scan within the candidate budget

The filter derives the candidate against the salted verifier of every user in
the authorized scope, bounded by the candidate budgets of
[D-032](D-032-gate-password-equality-searches-by-grant-and-candidate-budgets.md).

- Good, because no additional state or key exists, and the verifiers stay the
  only password data in storage.
- Bad, because every candidate costs one Argon2id derivation per user in scope.
  A single filter over a large inventory therefore takes minutes and the memory
  of many derivations.
- Bad, because the response time grows with the number of users in scope,
  which tells an observer how many users were compared.

### No password equality search

- Good, because no extra state or keys would exist.
- Bad, because RFC 7643 describes comparing passwords by equality filter, and
  clients that rely on it would have no way to do so.

## More Information

The verifiers themselves are recorded in
[D-033](D-033-store-structured-argon2id-verifiers-with-an-optional-host-pepper.md),
the protection of other temporary state in
[D-034](D-034-protect-cursor-state-and-temporary-secrets-with-data-protection.md).

### Re-evaluation Triggers

- A construction is selected; the leakage bounds above become its acceptance
  criteria.
- A supported engine offers a qualified equality search over protected values
  without server modules.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner as closed decisions of the project
  specification on 2026-10-30. They cover search state writes in EF, key
  generation and storage, the protection adapter and the size and activity
  leakage bounds. The design direction was accepted with them; the construction
  is otherwise still open.
- 2026-12-20: The password comparison this state serves is deferred, as D-032
  records; the record no longer describes an HTTP 503 answer.
- 2026-12-24: A missing key with dependent values stops the operation instead of
  being replaced.
- 2026-12-24: The record says that the search state is not built and that its
  construction is not decided. It names the maintenance event as leakage beyond
  an index guarantee, and logs, backups and a running server as separate limits.

### Implementation References

- [src/Doka.Scim.Protocol/Credentials/IScimIndexKeyProtection.cs](../../src/Doka.Scim.Protocol/Credentials/IScimIndexKeyProtection.cs)
- [src/Doka.AspNetCore.Scim/Credentials/ScimIndexKeyProtection.cs](../../src/Doka.AspNetCore.Scim/Credentials/ScimIndexKeyProtection.cs)
- [src/Doka.Scim.Protocol/Credentials/ScimIndexKeyBinding.cs](../../src/Doka.Scim.Protocol/Credentials/ScimIndexKeyBinding.cs)

### Sources

- [RFC 7643, section 4.1.1, Singular Attributes](https://www.rfc-editor.org/rfc/rfc7643.html#section-4.1.1) (primary source; retrieved 2026-10-24). `password` compared by an equality filter.
