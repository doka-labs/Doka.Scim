---
id: D-037
status: implemented
date: 2026-12-26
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

A client that sends a PUT or PATCH with `If-Match` and loses the response cannot
tell whether the write committed. When it repeats the request, the first attempt
may have changed the resource version. The repetition then fails its
precondition with HTTP 412 although the intended change is in place. RFC 9110
section 13.1.1 allows an origin server to answer success instead of 412. The
server must be able to tell that the requested change has already been applied.
A second question arises when the provider stores a PUT in a form that differs
from the received body, for example after normalization. Two binding RFCs
contradict each other here:

- RFC 7644 section 3.14: "When supported, SCIM ETags MUST be specified as an
  HTTP header and SHOULD be specified within the 'version' attribute
  contained in the resource's 'meta' attribute."
- RFC 9110 section 9.3.4 restricts validator fields such as ETag or
  Last-Modified in a successful response to PUT. An origin server "MUST NOT
  send" one unless the representation data "was saved without any transformation
  applied to the content". The validator must also reflect the new
  representation.

A SCIM provider that supports ETags cannot meet both for `ETag` after a
transformed PUT. For `Last-Modified` there is no contradiction: no SCIM RFC
requires that header, so only RFC 9110 applies to it.

How does the provider answer a repeated conditional write, and which
validators does it send after a transformed PUT?

## Decision Drivers

- A client can safely retry a lost conditional write without a spurious
  failure.
- A success is confirmed only with evidence that exactly this write, by this
  client, under current authorization, was applied.
- A repetition never applies a change twice.
- Where two binding RFCs contradict each other, the SCIM-specific rule is
  the default and the host can choose the other rule explicitly, as
  [D-058](D-058-never-let-a-record-replace-a-specification-duty.md) allows.

## Considered Options

- Confirm a proven repeat by default, with a strict 412 policy per grant
- Always answer HTTP 412 to a failed precondition
- Repeat detection through an idempotency key header

## Decision Outcome

Chosen option: "Confirm a proven repeat by default, with a strict 412 policy
per grant", because a client with a bound logical write identity can retry
safely. Every repetition without matching evidence still fails its
precondition.

The provisions of this decision are:

- A host-bound `ScimLogicalWriteIdentity` holds the operation identifier, the
  client incarnation and the authorization revision. With it, a PUT or PATCH
  under `If-Match` or `If-Unmodified-Since` stores evidence of the write. So
  does a Bulk PUT or PATCH with `version`. A repetition with the same identity
  whose precondition no longer holds receives the original success under the
  same response rules as the original: HTTP 200 with the same body, HTTP 204 for
  a PATCH under `PreferNoContentForPatch` without `attributes`, or the same Bulk
  result with its `version`. A stale `If-Match` of such a repetition therefore
  does not produce HTTP 412. It changes nothing and adds no journal entry and no
  delivery message.
- Without that evidence, or with another operation identifier, the repetition
  receives HTTP 412. `StrictWritePreconditions` on the grant answers 412 even
  with evidence.
- DELETE is never confirmed this way.
- Evidence that cannot be authenticated returns HTTP 503 and changes nothing.
- By default the response to a successful PUT carries `ETag`, also when the
  stored representation differs from the received bytes. This follows RFC 7644
  section 3.14, the SCIM-specific rule. The PUT example in section 3.5.1 also
  shows the header. This is the reading of this project for SCIM resources. It
  is no general exception from RFC 9110.
- A host that sets `ScimPutValidatorOptions.Rule` to
  `ScimPutValidatorRule.Rfc9110UntransformedOnly` follows RFC 9110 section 9.3.4
  for `ETag` too. The response then carries `ETag` only with proof that the
  stored representation equals the received bytes.
- Under both values the response carries `Last-Modified` only with that proof,
  even when the host supplies a modification time. The SCIM resource routes have
  no such proof, because the store parses and canonicalizes every resource, so
  their PUT responses never carry the header.
- In every case a qualified `meta.version` stays in the body under the normal
  returned and projection rules.

### Consequences

- Good, because retries after lost responses succeed exactly once.
- Good, because confirmation needs evidence bound to the host's identity of
  the write, so a different client cannot trigger it.
- Good, because a SCIM client receives the entity tag of every successful PUT as
  RFC 7644 section 3.14 requires. A host bound to the HTTP rule can still select
  it.
- Bad, because the host has to supply a logical write identity for the
  confirmation to apply.
- Bad, because the default sends `ETag` after a transformed PUT, which RFC 9110
  section 9.3.4 forbids. A generic HTTP client that takes the header as proof of
  unchanged storage keeps its sent bytes as the current representation, although
  the stored one differs. A host with such clients selects the HTTP rule and
  leaves them to read the resource again for the validator.
- Bad, because a client that needs `Last-Modified` after a PUT has to read the
  resource again.

### Confirmation

Checks already performed by the test suites:

- `ScimWriteConfirmationSpecification` returns HTTP 200 with the confirmed
  `ETag` and without a journal entry for a replay. It keeps tags and journal
  after every replay. A replay whose field has become read-only for the caller
  returns HTTP 200 without a journal entry.
- `ScimWriteConfirmationHttpTests` returns HTTP 412 under
  `StrictWritePreconditions` despite the proven commit and without effect;
  `ScimIdentityJourneyTests.WriteConfirmation.Retry` covers the strict host.
- `ScimUserPutValidatorTests` sends PUT requests to the SCIM resource route.
  Under both rules a transformed PUT answers without `Last-Modified`, with and
  without a modification time from the host. By default it carries the `ETag` of
  the following GET, under the HTTP rule it carries none. A confirmed repetition
  carries the same headers as the original.
- `ScimPutValidatorTests` checks each header of the writer separately: without
  proof of unchanged storage no `Last-Modified` under any rule, with proof both
  validators under both rules. `ScimRepresentationTests` returns the body
  without validator headers when the committed bytes differ from the received
  bytes under the HTTP rule.

## Pros and Cons of the Options

### Confirm a proven repeat by default, with a strict 412 policy per grant

- Good, because it follows the allowance of RFC 9110 for already applied
  changes.
- Bad, because the provider stores evidence for each conditional write with a
  bound identity.

### Always answer HTTP 412 to a failed precondition

- Good, because no evidence would be stored.
- Bad, because a client that lost a response could not distinguish its own
  committed write from a conflicting one. It would have to re-read and guess.

### Repeat detection through an idempotency key header

The IETF HTTPAPI working group drafts an `Idempotency-Key` request header. A
client marks repetitions of the same request with it. Several payment and cloud
APIs use such a key.

- Good, because the client states the repetition explicitly, and the server
  can answer it from a stored response independent of preconditions.
- Bad, because the header is still a draft and SCIM does not define it, so
  SCIM clients cannot be expected to send it.
- Bad, because a key alone does not bind the repetition to the same client
  incarnation and authorization revision. A replayed key could obtain a success
  it is no longer entitled to, unless the provider adds that binding anyway.

## More Information

The host binding is described in
[Repeats of a conditional write](../reference/conditional-requests.md#repeats-of-a-conditional-write).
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
- 2026-12-22: Dominic Kalkbrenner decided that RFC 7644 section 3.14 and RFC
  9110 section 9.3.4 contradict each other after a transformed PUT. The
  SCIM rule is the default, so the response carries `ETag`; the host option
  `ScimPutValidatorOptions` selects the HTTP rule. The earlier text followed
  RFC 9110 without an option.
- 2026-12-25: The confirmation names the replay of a field that has become
  read-only. It claimed two checks that no test performs.
- 2026-12-26: `Last-Modified` after a PUT follows RFC 9110 section 9.3.4 under
  both rules. The earlier text sent it by default without proof of unchanged
  storage, although no SCIM RFC requires it.

### Implementation References

- [src/Doka.Scim.Protocol/Provisioning/IScimWriteConfirmation.cs](../../src/Doka.Scim.Protocol/Provisioning/IScimWriteConfirmation.cs)
- [tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Journal/ScimWriteConfirmationSpecification.cs](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Journal/ScimWriteConfirmationSpecification.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Conditions/ScimRepresentationTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Conditions/ScimRepresentationTests.cs)
- [src/Doka.AspNetCore.Scim/Conditions/ScimPutValidatorOptions.cs](../../src/Doka.AspNetCore.Scim/Conditions/ScimPutValidatorOptions.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Conditions/ScimPutValidatorTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Conditions/ScimPutValidatorTests.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimUserPutValidatorTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimUserPutValidatorTests.cs)

### Sources

- [RFC 9110, section 13.1.1, If-Match](https://www.rfc-editor.org/rfc/rfc9110.html#section-13.1.1) (primary source; retrieved 2026-12-15). An origin server may respond with success when the requested change has already been applied.
- [RFC 9110, section 9.3.4, PUT](https://www.rfc-editor.org/rfc/rfc9110.html#section-9.3.4) (primary source; retrieved 2026-12-15). An origin server MUST NOT send a validator field in a successful PUT response unless the content was saved without transformation.
- [RFC 7644, section 3.14, Versioning Resources](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.14) (primary source; retrieved 2026-12-22). "SCIM ETags MUST be specified as an HTTP header".
- [RFC 7644, section 3.5.1, Replacing with PUT](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.5.1) (primary source; retrieved 2026-12-26). The example response to a PUT carries `ETag` and no `Last-Modified` header.
