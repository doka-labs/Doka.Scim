---
id: D-018
status: implemented
date: 2026-12-26
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "What the Location of an accepted asynchronous request points to, how a client reaches each completion of a Bulk request, and which subject the completion of a failed creation names"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-018 -- Answer asynchronous Bulk requests with a result directory

## Context and Problem Statement

RFC 9967 lets a client ask for asynchronous processing. The provider answers
HTTP 202 with an empty body, `Set-Txn` and a `Location`. The location is either
a URI where the completion event can be retrieved or the normal SCIM location.
For a Bulk request RFC 9967 requires one completion event per operation, with
the transaction `txn:index` for the zero-based index of the operation. A Bulk
request with ten operations therefore has ten completion events, but the
response has only one `Location`. Section 2.5.1.1 requires that `Location` to be
a URI where the completion event can be retrieved, or the normal SCIM location.
It does not say which event or how a client finds the others.

What does the `Location` of an accepted asynchronous request point to? How does
a client reach the completion of each operation of a Bulk request? Which subject
does the completion of a failed creation name?

## Decision Drivers

- The `Location` takes one of the two forms RFC 9967 section 2.5.1.1 allows
  with MUST.
- One stable entry point for the whole Bulk request, usable as soon as the
  request is accepted and before any operation completed.
- The entry point does not depend on the state, the deadline or the rights of
  one particular operation.
- Every completion stays retrievable on its own, with its own pending,
  success, error, authorization and expiry behavior.
- A caller sees only the operations it may navigate to.

## Considered Options

- Location names a protected result directory that links each completion
- Location names the completion of one designated operation, with a separate
  directory address

## Decision Outcome

Chosen option: "Location names the completion of one designated operation,
with a separate directory address", because only this form meets RFC 9967
section 2.5.1.1. The directory in the `Link` header stays the one entry point
for the whole request that depends on no single operation.

The provisions of this decision are:

- The `Location` of an accepted asynchronous Bulk request is the completion
  of operation 0, `/AsyncResults/{txn}/0` below the service base.
- The response also carries a `Link` header with `rel="linkset"` to the
  result directory `/AsyncResults/{txn}`.
- A GET of the directory returns an RFC 9264 linkset as
  `application/linkset+json` with the Doka profile
  `urn:uuid:c99bd400-4e88-4fb9-846f-5e322815655f`. It links the completion of
  each operation the caller may navigate to by its original index, and copies
  no completion content.
- The directory is available right after acceptance. HTTP 200 on the directory
  says that the navigation was delivered. Each linked completion may still be
  pending and answers HTTP 202 until its operation ran.
- An operation the caller may not navigate to is left out of the directory. Its
  own address is authorized separately and answers HTTP 404 when the caller may
  not read the result. Another actor receives HTTP 404 for the
  directory. Validators change with the visible set. A conditional GET or HEAD
  with `If-None-Match` and the current validator returns HTTP 304 while the
  visible set is unchanged. A HEAD without a condition returns HTTP 200 without
  a body. While an operation is pending its completion answers HTTP 202, or HTTP
  404 when `ScimAsyncOptions.ConcealPending` is set.
- An asynchronously accepted single-resource request answers with a
  `Location` of `/AsyncResults/{txn}` by default. It carries the normal SCIM
  resource location, the other form RFC 9967 allows, when the request used
  the `/Me` alias or `ScimAsyncOptions.UseResourceLocation` is set. Clients
  follow the `Location` they receive (RFC 9967 section 2.5.1.1).
- The completion of a failed creation names the reserved identifier in
  `sub_id.uri`, for example `/Users/{id}`. It carries no `location` and no
  `version`, because no resource exists. A GET of that path answers HTTP 404.

### Consequences

- Good, because the `Location` is a completion URI, the form RFC 9967 asks
  for.
- Good, because a client has one address for the whole Bulk request from the
  moment of acceptance, through the `Link` header.
- Good, because the result of one operation, its deletion or a lost right to
  it never makes the other results unreachable.
- Good, because `ScimCompletionDirectory.Read` lets a client or a host
  component validate the linkset and obtain the visible original indices.
- Bad, because the directory is a Doka profile on top of RFC 9967. A general
  SCIM client does not know it. It has to be told how to read the linkset.
- Bad, because the `Location` depends on operation 0. When that operation is
  hidden from the caller or expired, the `Location` answers like any hidden
  or expired completion, and the client uses the directory.

### Confirmation

Checks already performed by the test suites:

- `ScimAsyncJourneyTests.BulkDirectory` shows how the directory behaves. It
  lists every visible index. It lists only the visible child under a new
  validator when one child is hidden. It returns an empty linkset when no child
  is visible. It answers HTTP 304 to a HEAD with `If-None-Match` and the
  current validator while the visible set is unchanged. It answers HTTP 404 to
  another actor and for a hidden child. It lists every operation of a deferred
  Bulk request. A child answers HTTP 202 before the worker runs. Afterwards it
  carries its original index, method, status and `bulkId`.

- `ScimAsyncJourneyTests.BulkLocation` shows the `Location` of an accepted
  asynchronous Bulk request naming the completion of operation 0. It also
  shows a `Link` header with `rel="linkset"` naming the directory. An accepted
  single request names its completion, or the resource when
  `UseResourceLocation` is set.
- `ScimAsyncOperationSpecification.Reservations` lets an accepted creation fail
  because its `userName` was taken. The completion has status 409 and no
  `location`. Every adapter test project runs it.

## Pros and Cons of the Options

### Location names a protected result directory that links each completion

- Good, because there is no designated first operation and no special role
  for any operation.
- Good, because navigation and result lifecycles are separate contracts.
- Bad, because a client needs one more request before the first completion.
- Bad, because a directory as `Location` is neither form RFC 9967 section
  2.5.1.1 allows.

### Location names the completion of one designated operation, with a separate directory address

- Good, because a GET on the `Location` returns a completion event directly,
  which is the most literal reading of RFC 9967 for a single operation.
- Bad, because the whole request still needs a directory, so there are two
  entry roles instead of one.
- Bad, because the directory address needs its own contract and qualification.
  It must stay reachable when the designated operation is pending, expired,
  deleted or no longer visible to the caller.

## More Information

No source defines a retrieval URL per Bulk operation. RFC 9967 and every
draft version from -00 to -16 only define the `txn:index` claim. The draft
author states that the provider calculates the retrieval URL (GitHub issue 7).
A form such as `<Location>:<index>` has no basis in these sources.

RFC 9967 section 2.1 requires `sub_id.uri` in every SCIM event and describes it
as the path of a resource. It does not say what the completion of a creation
contains when no resource was created. Figure 15 shows a failed PUT, whose
resource exists. The reserved identifier fulfills the MUST without naming
another resource. This question is open in the RFC, and no erratum answers it.

A completion token carries only `misc:asyncresp`. RFC 9967 neither requires
nor forbids further events in it. All its completion examples carry only
`misc:asyncresp`, and section 2.2 allows several SETs with one `txn`. The
author describes separate SETs for a provisioning change and the completion
(GitHub issue 15, mailing list 2023-09-26). The provider therefore delivers
provisioning events through the SET feed.

Microsoft Entra ID and Okta do not send asynchronous SCIM requests and do not
consume SCIM events. Entra does not support Bulk. Their security event
features use CAEP and RISC without a relation to SCIM provisioning.

Whether a completion carries the resource of a successful operation is
recorded in [D-017](D-017-return-permitted-success-bodies-by-default.md).
Reading the directory without the HTTP provider is described in
[Read an asynchronous Bulk result directory](../guides/without-http-provider.md#read-an-asynchronous-bulk-result-directory).

### Re-evaluation Triggers

- A revision or erratum of RFC 9967 defines how a Bulk `Location` refers to
  several completion events.
- A revision or erratum of RFC 9967 defines the subject of a failed creation.
- A supported client cannot follow the `Link` header to the directory.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner as a closed decision of
  the project specification, which compared both options, before
  implementation.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-20: The Location of an accepted asynchronous Bulk request names the
  completion of operation 0, as RFC 9967 section 2.5.1.1 requires. The
  directory moves to a Link header with rel linkset. The code and its test are
  pending.
- 2026-12-21: The Location of operation 0 and the linkset of the directory are
  implemented with their test.
- 2026-12-22: More Information records the sources on retrieval URLs per Bulk
  operation and on the content of a completion token.
- 2026-12-24: A reference to D-012 is removed, because that record does not
  decide this point.
- 2026-12-24: Scope and question include the Location of a single request,
  which the provisions already decided. A test proves `UseResourceLocation`.
- 2026-12-24: The record names the subject of a failed creation, which RFC 9967
  leaves open. Behavior is unchanged.
- 2026-12-24: The record separates the right to navigate to an operation from
  the right to read its result, as the code does. Behavior is unchanged.
- 2026-12-26: Confirmation names the `If-None-Match` header of the conditional
  HEAD. Behavior is unchanged.

### Implementation References

- [src/Doka.Scim.Protocol/Async/ScimCompletionDirectory.cs](../../src/Doka.Scim.Protocol/Async/ScimCompletionDirectory.cs)
- [src/Doka.Scim.Protocol/Async/ScimAsyncResultOperation.cs](../../src/Doka.Scim.Protocol/Async/ScimAsyncResultOperation.cs)
- [src/Doka.Scim.Protocol/Async/ScimAsyncBulkRequests.Acceptance.cs](../../src/Doka.Scim.Protocol/Async/ScimAsyncBulkRequests.Acceptance.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Async/ScimAsyncJourneyTests.BulkDirectory.cs](../../tests/Doka.AspNetCore.Scim.Tests/Async/ScimAsyncJourneyTests.BulkDirectory.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Async/ScimAsyncJourneyTests.BulkLocation.cs](../../tests/Doka.AspNetCore.Scim.Tests/Async/ScimAsyncJourneyTests.BulkLocation.cs)

### Sources

- [RFC 9967, section 2.5.1.1, Making an Asynchronous SCIM Request](https://www.rfc-editor.org/rfc/rfc9967.html#section-2.5.1.1) (primary source; retrieved 2026-10-24). HTTP 202 with `Set-Txn` and a `Location` that is a completion URI or the normal SCIM location.
- [RFC 9967, section 2.5.1.2, Asynchronous Bulk Endpoint Requests](https://www.rfc-editor.org/rfc/rfc9967.html#section-2.5.1.2) (primary source; retrieved 2026-10-24). One completion event per operation with `txn:index`.
- [RFC 9264, Linkset: Media Types and a Link Relation Type for Link Sets](https://www.rfc-editor.org/rfc/rfc9264.html) (primary source; retrieved 2026-12-15). `application/linkset+json` and its `profile` parameter.
- [RFC 9967 (rfc9967.txt), sections 2.1, 2.2, 2.5.1.3 and 5](https://www.rfc-editor.org/rfc/rfc9967.txt) (primary source; retrieved 2026-12-22). 2.2: "MAY result in multiple SETs issued each with distinct "jit" values and a common "txn" value"; figures 14 to 19 carry only `misc:asyncresp`; section 5: "a URI for retrieving the event result".
- [RFC 9967 errata](https://errata.rfc-editor.org/rfc9967) (primary source; retrieved 2026-12-22). "No matching errata found".
- [RFC 8417, Security Event Token, section 2.2](https://www.rfc-editor.org/rfc/rfc8417.txt) (primary source; retrieved 2026-12-22). "The "events" claim MUST NOT be used to express multiple independent logical events.".
- [draft-ietf-scim-events history, versions -00 to -16](https://datatracker.ietf.org/doc/draft-ietf-scim-events/history/) (primary source; retrieved 2026-12-22). Bulk added in -03, separator ":" from -04, zero-based index from -12, no URL per Bulk operation.
- [draft-ietf-scim-events issue 7, completion retrieval URL](https://github.com/ietf-scim-wg/draft-ietf-scim-events/issues/7) (primary source; retrieved 2026-12-22). Phil Hunt 2023-07-09: "The only requirement is that the SCIM service provider be able to calculate the URL.".
- [draft-ietf-scim-events issue 15, several SETs with one txn](https://github.com/ietf-scim-wg/draft-ietf-scim-events/issues/15) (primary source; retrieved 2026-12-22). Phil Hunt 2023-11-27: "multiple sets can have same txn if publisher chooses to issue separate sets for the same txn".
- [SCIM WG mailing list, "Possibility of Async bulk requests"](https://mailarchive.ietf.org/arch/msg/scim/vCKcKFInw7qvk0a2j1cUG2xp-F0/) (primary source; retrieved 2026-12-22). Phil Hunt 2023-09-26: "Each embedded operation would generate a separate SET event".
- [SCIM WG mailing list, one event per operation](https://mailarchive.ietf.org/arch/msg/scim/inyYWh_mEhF6XbHk1ODxrQkqoPE/) (primary source; retrieved 2026-12-22). Phil Hunt 2023-11-09: "there SHOULD be one event submitted for each operation submitted in the original request".
- [IETF 118 SCIM minutes](https://datatracker.ietf.org/meeting/118/materials/minutes-118-scim-202311091400-00) (primary source; retrieved 2026-12-22). "The receiver would know based on the number of transactions sent.".
- [i2scim, implementation by the RFC author](https://github.com/i2-open/i2scim) (primary source; retrieved 2026-12-22). Bulk `txn` as `getTxnId() + ":" + (requestNum - 1)`, separate events for provisioning and `asyncresp`.
- [HarryKodden/scim, implementation](https://github.com/HarryKodden/scim) (primary source; retrieved 2026-12-22). "one misc:asyncresp SET per operation with txn values {Set-Txn}:0, {Set-Txn}:1"; provisioning SETs "are still emitted when the operation completes".
- [SCIM WG mailing list, Workday on per-operation events](https://mailarchive.ietf.org/arch/msg/scim/xntyyBfOqKhTXn0DXmYyKjqvuJE/) (primary source; retrieved 2026-12-22). Jennifer Schreiber 2023-10-20 agrees with one SET per operation.
- [Microsoft Zero Trust, secure with CAE](https://learn.microsoft.com/en-us/security/zero-trust/develop/secure-with-cae) (primary source; retrieved 2026-12-22). "Microsoft Entra ID sends an event to CAE-enabled Microsoft resources".
- [Okta SSF receiver guide](https://developer.okta.com/docs/guides/configure-ssf-receiver/main/) (primary source; retrieved 2026-12-22). Receives RISC and Okta risk events, no SCIM events.
- [Microsoft Entra SCIM provisioning tutorial](https://learn.microsoft.com/en-us/entra/identity/app-provisioning/use-scim-to-provision-users-and-groups) (primary source; retrieved 2026-12-22). "While we don't support SCIM /Bulk today"; no asynchronous requests or SCIM events.
- [Microsoft Entra continuous access evaluation](https://learn.microsoft.com/en-us/entra/identity/conditional-access/concept-continuous-access-evaluation) (primary source; retrieved 2026-12-22). CAE based on CAEP for Microsoft services, no relation to SCIM.
- [Okta Shared Signals Framework](https://help.okta.com/oie/en-us/content/topics/itp/shared-signals.htm) (primary source; retrieved 2026-12-22). "Okta can be configured to serve as an SSF transmitter or an SSF receiver", CAEP and RISC only.
- [Okta SSF transmitter SETs](https://developer.okta.com/docs/reference/ssf-transmitter-sets/) (primary source; retrieved 2026-12-22). Only session-revoked and credential-change events.
- [Okta SCIM 2.0 guide](https://developer.okta.com/docs/api/openapi/okta-scim/guides/scim-20/) (primary source; retrieved 2026-12-22). No Bulk, no asynchronous requests, no SCIM events.
- [OpenID Shared Signals Framework 1.0 Final](https://openid.net/specs/openid-sharedsignals-framework-1_0-final.html) (primary source; retrieved 2026-12-22). 4.2.1: "The "events" claim SHOULD contain only one event."; no SCIM reference.
