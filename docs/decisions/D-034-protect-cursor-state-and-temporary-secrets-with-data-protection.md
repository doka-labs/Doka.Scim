---
id: D-034
status: implemented
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Where cursor continuation state lives and which adapter protects it and other temporary provisioning secrets"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-034 -- Protect cursor state and temporary secrets with Data Protection

## Context and Problem Statement

RFC 9865 lets the provider choose what a cursor contains; it must be opaque to
the client and may expire. A cursor has to carry the search binding,
authorization revision and position of the next page. The provider also holds
other short-lived secrets that must not be readable from storage or the wire.
Examples are completion results that carry credentials, and write confirmations.
ASP.NET Core ships Data Protection, which hosts already configure for keys,
rotation and sharing between replicas.

Where does the cursor state live, and what protects it and the other
temporary secrets?

## Decision Drivers

- A cursor works across replicas without shared server memory.
- Large states do not produce oversized URLs or request bodies.
- A host that must not let state leave the server can keep all of it there.
- Protection uses the key management the host already runs.
- A protection failure never yields an unprotected or partially written
  state.

## Considered Options

- Protected self-contained cursors with an automatic EF reference for large
  states, protected by the Data Protection adapter
- Server-side cursor state only, keyed by a random identifier
- A provider-owned encryption key and format

## Decision Outcome

Chosen option: "Protected self-contained cursors with an automatic EF reference
for large states, protected by the Data Protection adapter", because most
cursors carry their state in the token. They need only an issuer proof that is
shared per key. Large ones stay short through a reference. Protection follows
the host's existing key management.

The provisions of this decision are:

- A cursor carries its protected continuation state by default. When the
  state is larger, the provider stores it in the EF model and the cursor
  carries a compact protected reference. A search grant can require references
  only (`ReferenceOnly`).
- The default protector for cursor state and temporary provisioning secrets is
  the ASP.NET Core Data Protection adapter under the host's existing
  configuration. A host can register its own qualified protector instead.
- The store keeps an issuer proof for the cursors it issued. Data Protection
  shares one proof per key; another protector needs one proof per cursor.
- A cursor protected under another protector or another purpose is rejected as
  `invalidCursor`. When the issuer proof shows that the provider issued the
  cursor and only the key is missing, the answer is HTTP 503. A cursor under a
  revoked key is `invalidCursor`. A protection failure while issuing returns
  HTTP 503 and clears the serialized state.
- Stored cursor state is bound to its tenant and source and returns nothing to
  another source.

### Consequences

- Good, because ordinary cursors store no position, only an issuer proof.
- Good, because key rotation, key storage and replica sharing come from the
  host's Data Protection setup.
- Good, because a host with strict data residency can keep every state on the
  server.
- Bad, because replicas must share Data Protection keys, or cursors issued by
  one replica fail on another.
- Bad, because large states add a database write per issued cursor.

### Confirmation

Checks already performed by the test suites:

- `ScimSearchCursorTests.Protection` clears every serialized state after a
  successful reference issue and reports HTTP 503 and clears the state when
  protection fails.
- `ScimSearchHttpTests.CursorState` continues a cursor of a custom protector on
  the issuing replica. It rejects it on a replica with another protector as
  `invalidCursor`. It ignores a payload of another Data Protection purpose.
- `ScimRootSearchSpecification` returns no cursor state to another source and
  the saved bytes to the saving source from another scope.

## Pros and Cons of the Options

### Protected self-contained cursors with an automatic EF reference for large states, protected by the Data Protection adapter

- Good, because in the common case the server keeps no position, only an
  issuer proof shared per Data Protection key.
- Bad, because two storage forms exist for the same state.

### Server-side cursor state only, keyed by a random identifier

- Good, because nothing but an identifier leaves the server.
- Bad, because every cursor costs a database write and cleanup, even for
  small searches; it remains available through `ReferenceOnly`.

### A provider-owned encryption key and format

- Good, because the provider would not depend on Data Protection.
- Bad, because the provider would have to manage key generation, rotation and
  distribution that the host already manages.

## More Information

The pagination methods are recorded in
[D-008](D-008-keep-rfc-7644-index-pagination-next-to-cursors.md).

### Re-evaluation Triggers

- A supported deployment cannot share Data Protection keys between replicas.
- Typical cursor states exceed the inline size often enough that references
  should be the default.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner as two closed decisions
  of the project specification, on the cursor storage and on the default
  protection adapter, before implementation.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-24: The provisions name the issuer proof and HTTP 503 for a cursor
  whose key is missing. Behavior is unchanged.

### Implementation References

- [src/Doka.Scim.Protocol/Search/ScimSearchCursors.cs](../../src/Doka.Scim.Protocol/Search/ScimSearchCursors.cs)
- [src/Doka.Scim.Protocol/Search/ScimSearchGrant.cs](../../src/Doka.Scim.Protocol/Search/ScimSearchGrant.cs)
- [src/Doka.EntityFrameworkCore.Scim/Cursors/EfScimCursorStateStore.cs](../../src/Doka.EntityFrameworkCore.Scim/Cursors/EfScimCursorStateStore.cs)

### Sources

- [RFC 9865, Cursor-Based Pagination of System of Cross-domain Identity Management (SCIM) Resources](https://www.rfc-editor.org/rfc/rfc9865.html) (primary source; retrieved 2026-10-24). Opaque cursors and their expiry.
- [ASP.NET Core Data Protection overview](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/introduction?view=aspnetcore-10.0) (primary source; retrieved 2026-12-15). Cryptographic API to protect data, including key management and rotation.
