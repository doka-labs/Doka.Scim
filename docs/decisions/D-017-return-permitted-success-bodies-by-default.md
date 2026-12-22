---
id: D-017
status: implemented
date: 2026-12-17
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Whether Bulk operation results and completion events carry the resource of a successful operation"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-017 -- Return permitted success bodies by default

## Context and Problem Statement

A Bulk response reports every operation with its `status`, `location`,
`method`, `bulkId` and `version`. RFC 7644 requires the `response` member for
an operation that did not succeed and lets the server omit it for normal
completion. RFC 9967 defines the asynchronous completion event as the same
single Bulk response operation, so the same choice exists for completion
events.

Does the provider return the resource of a successful operation, and can a
host turn that off?

## Decision Drivers

- A client can continue without an extra GET for every created or changed
  resource.
- A success body never shows more than the caller may read: it is the same
  authorized projection as the single-resource response.
- Errors keep their required SCIM error body in every mode.
- The wire format stays the one RFC 7644 and RFC 9967 define, without a new
  envelope.

## Considered Options

- Include permitted success bodies by default with a host opt-out
- Omit success bodies by default with a host opt-in
- Always omit success bodies

## Decision Outcome

Chosen option: "Include permitted success bodies by default with a host
opt-out", because clients receive the result of each write without a further
request, while a host that wants smaller responses or completion events can
use the omission RFC 7644 allows, separately for Bulk responses and for
completion events.

The provisions of this decision are:

- `ScimBulkOptions.IncludeSuccessResponses` is true by default. A successful
  operation of a synchronous Bulk request carries its authorized resource under
  `Operations[].response`.
- `ScimAsyncOptions.IncludeSuccessBody`, also true by default, governs the
  `response` member of completion events for asynchronous requests, which use
  the single Bulk response operation form. It is a separate option, so a host
  can keep success bodies in Bulk responses and omit them from completion
  events, or the other way round.
- With an option set to false, successful operations omit `response`; status,
  location, method, `bulkId` and `version` stay. A failed operation always
  carries its SCIM error under `response`.
- A delete has no resource to return and reports HTTP 204 without `response`.

### Consequences

- Good, because a client sees the stored state of every write in the same
  response.
- Good, because the body is the projection the caller would see on a GET, so
  hidden fields and secrets such as passwords never appear.
- Good, because the opt-out uses the omission RFC 7644 already allows, so
  clients that tolerate either form need no change.
- Bad, because large Bulk requests and completion events grow with the size
  of the returned resources.
- Bad, because a client cannot ask for the other mode per request; the host
  decides.
- Bad, because hosts have to set two options to omit success bodies
  everywhere.

### Confirmation

Checks already performed by the test suites:

- `ScimBulkPartResultTests` shows that with the default the resource of every
  write is embedded, that with the opt-out every part result has no `response`
  member while a failed part keeps its error body, that a delete returns
  HTTP 204 without `response`, and that a created user is returned without
  password or verifier.
- `ScimAsyncJourneyTests.BulkProjection` restarts the host with different
  values of the two options and shows that a waited asynchronous Bulk response
  follows the Bulk option and a deferred completion follows the completion
  option, and that a required error stays under attribute selection.

## Pros and Cons of the Options

### Include permitted success bodies by default with a host opt-out

- Good, because the default answers what the client most often needs next.
- Good, because the host keeps control over the response size.
- Bad, because the default responses are larger than the minimum.

### Omit success bodies by default with a host opt-in

- Good, because default responses and events are small.
- Bad, because clients that need the stored state must read every resource
  again, which doubles the requests for a provisioning run.

### Always omit success bodies

- Good, because the response size depends only on the number of operations.
- Bad, because no host could give its clients the stored state, although
  RFC 7644 allows it.

## More Information

The Bulk options and limits are described in
[hosting.md, Bulk dispatch and admission](../hosting.md#bulk-dispatch-and-admission).
How a client retrieves the completion events of an asynchronous Bulk request
is recorded in
[D-018](D-018-answer-asynchronous-bulk-requests-with-a-result-directory.md).

### Re-evaluation Triggers

- A supported client needs the other mode per request.
- Response or event sizes become a measurable problem for typical Bulk
  requests.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner as two closed decisions
  of the project specification, one for synchronous Bulk results and one for
  completion events, before implementation.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.

### Implementation References

- [src/Doka.Scim.Protocol/Bulk/ScimBulkOptions.cs](../../src/Doka.Scim.Protocol/Bulk/ScimBulkOptions.cs)
- [src/Doka.AspNetCore.Scim/Bulk/ScimBulkEndpoints.cs](../../src/Doka.AspNetCore.Scim/Bulk/ScimBulkEndpoints.cs)
- [src/Doka.Scim.Protocol/Async/ScimAsyncOptions.cs](../../src/Doka.Scim.Protocol/Async/ScimAsyncOptions.cs)
- [src/Doka.Scim.Protocol/Async/ScimAsyncExecutor.Write.cs](../../src/Doka.Scim.Protocol/Async/ScimAsyncExecutor.Write.cs)
- [src/Doka.Scim.Protocol/Async/ScimAsyncBulkRequests.Results.cs](../../src/Doka.Scim.Protocol/Async/ScimAsyncBulkRequests.Results.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Bulk/ScimBulkPartResultTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Bulk/ScimBulkPartResultTests.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Async/ScimAsyncJourneyTests.BulkProjection.cs](../../tests/Doka.AspNetCore.Scim.Tests/Async/ScimAsyncJourneyTests.BulkProjection.cs)

### Sources

- [RFC 7644, section 3.7, Bulk Operations](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.7) (primary source; retrieved 2026-10-24). The server MAY omit the response body for normal completion and MUST include it otherwise.
- [RFC 9967, section 2.5.1.3, urn:ietf:params:scim:event:misc:asyncresp](https://www.rfc-editor.org/rfc/rfc9967.html#section-2.5.1.3) (primary source; retrieved 2026-10-24). The completion event payload is the same as a single Bulk response operation.
