---
id: D-037
status: implemented
date: 2026-12-17
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Answer to a repeated conditional write whose precondition fails because the first attempt committed, and validators after a transformed PUT"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-037 -- Confirm proven repeats of conditional writes

## Context and Problem Statement

A client that sends a PUT or PATCH with `If-Match` and loses the response
cannot tell whether the write committed. When it repeats the request, the
first attempt may have changed the resource version, so the repetition fails
its precondition with HTTP 412 although the intended change is in place.
RFC 9110 section 13.1.1 allows an origin server to answer success instead of
412 when it can tell that the requested change has already been applied.
A second question arises when the provider stores a PUT in a form that
differs from the received body, for example after normalization: RFC 9110
section 9.3.4 forbids validator fields in a successful PUT response unless
the content was saved without any transformation, but RFC 7644 places the
version in `meta.version` of the body as well.

How does the provider answer a repeated conditional write, and which
validators does it send after a transformed PUT?

## Decision Drivers

- A client can safely retry a lost conditional write without a spurious
  failure.
- A success is confirmed only with evidence that exactly this write, by this
  client, under current authorization, was applied.
- A repetition never applies a change twice.
- Validators never claim that the client's bytes are the stored
  representation when they are not.

## Considered Options

- Confirm a proven repeat by default, with a strict 412 policy per grant
- Always answer HTTP 412 to a failed precondition
- Repeat detection through an idempotency key header

## Decision Outcome

Chosen option: "Confirm a proven repeat by default, with a strict 412 policy
per grant", because a client with a bound logical write identity can retry
safely, while every repetition without matching evidence still fails its
precondition.

The provisions of this decision are:

- With a host-bound `ScimLogicalWriteIdentity` (operation identifier, client
  incarnation and authorization revision), a PUT or PATCH under `If-Match` or
  `If-Unmodified-Since`, or a Bulk PUT or PATCH with `version`, stores evidence
  of the write. A repetition with the same identity whose precondition no
  longer holds receives the original success under the same response rules
  as the original: HTTP 200 with the same body, HTTP 204 for a PATCH under
  `PreferNoContentForPatch` without `attributes`, or the same Bulk result with
  its `version`. A stale `If-Match` of such a repetition therefore does not
  produce HTTP 412. It changes nothing and adds no
  journal entry and no delivery message.
- Without that evidence, or with another operation identifier, the repetition
  receives HTTP 412. `StrictWritePreconditions` on the grant answers 412 even
  with evidence.
- DELETE is never confirmed this way.
- Evidence that cannot be authenticated returns HTTP 503 and changes nothing.
- After a PUT whose stored representation differs from the received bytes,
  the response carries no `ETag` and no `Last-Modified`; an existing
  qualified `meta.version` stays in the body under the normal returned and
  projection rules.

### Consequences

- Good, because retries after lost responses succeed exactly once.
- Good, because confirmation needs evidence bound to the host's identity of
  the write, so a different client cannot trigger it.
- Good, because clients never cache a validator for bytes the provider did not
  store.
- Bad, because the host has to supply a logical write identity for the
  confirmation to apply.
- Bad, because a client that needs the validator after a transformed PUT has
  to read the resource again.

### Confirmation

Checks already performed by the test suites:

- `ScimWriteConfirmationSpecification` returns HTTP 200 with the confirmed
  `ETag` and without a journal entry for a replay, keeps tags and journal
  after every replay, refuses a replay without the write grant with HTTP 403,
  and fails a selector write after its selector revision rotated.
- `ScimWriteConfirmationHttpTests` returns HTTP 412 under
  `StrictWritePreconditions` despite the proven commit and without effect;
  `ScimIdentityJourneyTests.WriteConfirmation.Retry` covers the strict host.
- `ScimRepresentationTests` returns the body without validator headers when
  the committed bytes differ from the received bytes;
  `ScimAccountProjectionHostConcurrentWriteSpecification` returns HTTP 200
  without a validator and with the new version in the body for a retried
  loser.

## Pros and Cons of the Options

### Confirm a proven repeat by default, with a strict 412 policy per grant

- Good, because it follows the allowance of RFC 9110 for already applied
  changes.
- Bad, because the provider stores evidence for each conditional write with a
  bound identity.

### Always answer HTTP 412 to a failed precondition

- Good, because no evidence would be stored.
- Bad, because a client that lost a response could not distinguish its own
  committed write from a conflicting one, and would have to re-read and guess.

### Repeat detection through an idempotency key header

The IETF HTTPAPI working group drafts an `Idempotency-Key` request header with
which a client marks repetitions of the same request, and several payment and
cloud APIs use such a key.

- Good, because the client states the repetition explicitly, and the server
  can answer it from a stored response independent of preconditions.
- Bad, because the header is still a draft and SCIM does not define it, so
  SCIM clients cannot be expected to send it.
- Bad, because a key alone does not bind the repetition to the same client
  incarnation and authorization revision, so a replayed key could obtain a
  success it is no longer entitled to unless the provider adds that binding
  anyway.

## More Information

The host binding is described in
[hosting.md, Confirm a repeated conditional write](../hosting.md#confirm-a-repeated-conditional-write)
and [journal.md, Confirmation of a conditional write](../journal.md#confirmation-of-a-conditional-write).
Validators per representation are recorded in
[D-009](D-009-version-each-authorized-representation.md).

### Re-evaluation Triggers

- A supported client relies on HTTP 412 for repetitions of its own writes.
- Evidence storage becomes a measurable share of write cost.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner as two closed decisions
  of the project specification, on the confirmation default and on validators
  after a transformed PUT, before implementation.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.

### Implementation References

- [src/Doka.Scim.Protocol/Provisioning/IScimWriteConfirmation.cs](../../src/Doka.Scim.Protocol/Provisioning/IScimWriteConfirmation.cs)
- [tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Journal/ScimWriteConfirmationSpecification.cs](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Journal/ScimWriteConfirmationSpecification.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Conditions/ScimRepresentationTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Conditions/ScimRepresentationTests.cs)

### Sources

- [RFC 9110, section 13.1.1, If-Match](https://www.rfc-editor.org/rfc/rfc9110.html#section-13.1.1) (primary source; retrieved 2026-12-15; an origin server may respond with success when the requested change has already been applied)
- [RFC 9110, section 9.3.4, PUT](https://www.rfc-editor.org/rfc/rfc9110.html#section-9.3.4) (primary source; retrieved 2026-12-15; an origin server MUST NOT send a validator field in a successful PUT response unless the content was saved without transformation)
- [RFC 7644, section 3.14, Versioning Resources](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.14) (primary source; retrieved 2026-10-24; entity tags and `meta.version`)
