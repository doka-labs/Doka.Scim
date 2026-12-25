---
id: D-042
status: implemented
date: 2026-12-25
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Which resources a search covers when the host's provisioning access carries no explicit search grant"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-042 -- Search the whole inventory when the host passes no search grant

## Context and Problem Statement

A host can attach a `ScimSearchGrant` to a provisioning access to restrict the
objects a caller may find and the search options it may use. Many hosts only
authorize a client for one tenant and source and do not want to model search
separately. RFC 7644 lets clients list and filter every resource type they may
read and says nothing about a separate search authorization. A conformance
review found that searches and lists returned HTTP 404 as long as the host
passed no search grant. The client could nevertheless read each resource.

What does a search cover when the access carries no search grant?

## Decision Drivers

- A client authorized to read an inventory can list and filter it, as
  RFC 7644 expects, without extra host configuration.
- Field and object rights still apply to every result, count, filter and
  sort.
- A host that needs narrower search rights keeps them through an explicit
  grant.
- A permission change ends running cursors with or without a grant, as
  RFC 9865 section 5.2 asks with SHOULD and
  [D-036](D-036-define-cursor-pagination-rules-left-open-by-rfc-9865.md)
  decides.

## Considered Options

- No grant means the whole inventory of the caller's tenant and source with
  default search options
- No grant means no search

## Decision Outcome

Chosen option: "No grant means the whole inventory of the caller's tenant and
source with default search options", because a client that may read the
inventory can then search it like any SCIM client expects. Every other
authorization still applies.

The provisions of this decision are:

- A `ScimProvisioningAccess` without a search grant searches the whole
  inventory of its tenant and source with the default search options.
- Search authorization by the provisioning resolver, field read grants, the
  search rate limits and the filter restrictions on unreadable fields apply
  unchanged.
  [D-054](D-054-route-every-input-channel-through-scim-as-a-configured-client.md)
  defines the fields a channel can read.
- Such an access carries an authorization revision derived from the caller's
  effective read rights. These are the fields, and for typed attributes the type
  values, that its channel configuration and its provisioning access let it
  read. Every change of these rights changes the revision. Cursors issued under
  the old revision end with `invalidCursor`.
- A cursor issued without a grant is rejected once the host supplies a grant,
  unless that grant allows continuation from the prior revision.

### Consequences

- Good, because SCIM clients can list and filter without host search
  modeling.
- Good, because the default never exceeds what the caller may read.
- Good, because a change of read rights ends running cursors without an
  explicit grant.
- Bad, because a change of the read rights in the channel configuration ends the
  running cursor walks of that channel.

### Confirmation

Checks already performed by the test suites:

- `ScimSearchWithoutGrantTests` covers these cases. Without a grant it returns
  the full inventory, filters, sorts and searches over collection and root
  routes. It returns HTTP 404 when the search operation is not authorized. It
  omits unreadable fields and rejects filters on them with HTTP 403. It
  restricts objects and options under an explicit grant. It continues a cursor
  issued without a grant and rejects it after the host supplies one. It applies
  the search budget and publishes the effective search support in discovery.

- `ScimSearchCursorRightsTests` withdraws a field read right of a caller
  without a grant during a cursor walk; the next page returns HTTP 400
  `invalidCursor`. The same follows when only the readable type value of
  `emails` changes. Under unchanged rights the walk continues.
- The revision follows the read rights only. A withdrawn operation right ends
  the walk through the ordinary authorization answer, HTTP 403 or 404.

## Pros and Cons of the Options

### No grant means the whole inventory of the caller's tenant and source with default search options

- Good, because it matches how SCIM clients expect to use the API.
- Bad, because hosts have to know that the absence of a grant is not a denial.

### No grant means no search

- Good, because search would only exist where a host enabled it.
- Bad, because ordinary SCIM clients fail on list requests the RFC defines,
  and every host would have to model a grant just to allow them.

## More Information

The search grants are described in
[Authorized inventory](../reference/search.md#authorized-inventory).

### Re-evaluation Triggers

- A supported deployment needs search to be denied unless explicitly
  granted.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner on 2026-12-06 as a closed
  decision of the project specification, after the conformance review that
  found the HTTP 404.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-20: Without a search grant the authorization revision follows the
  effective read rights. A permission change then ends running cursors as RFC
  9865 section 5.2 asks; the earlier fixed revision let them survive. The code
  and its test are pending.
- 2026-12-20: Field read grants never hide a required schema extension or its
  required attributes, as RFC 7643 section 6 requires.
- 2026-12-21: The revision derived from the effective read rights is
  implemented with its tests.
- 2026-12-21: Operation rights stay outside the revision; their withdrawal
  ends a walk with HTTP 403 or 404.
- 2026-12-24: The rule for required schema extensions stands only in D-054.
- 2026-12-25: The readable type values of a channel join the revision; a cursor
  survived their change before. The provision names read rights only.

### Implementation References

- [src/Doka.Scim.Protocol/Search/ScimSearchGrant.cs](../../src/Doka.Scim.Protocol/Search/ScimSearchGrant.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Search/ScimSearchWithoutGrantTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Search/ScimSearchWithoutGrantTests.cs)
- [src/Doka.Scim.Protocol/Search/ScimSearchOperation.Policy.cs](../../src/Doka.Scim.Protocol/Search/ScimSearchOperation.Policy.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Search/ScimSearchCursorRightsTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Search/ScimSearchCursorRightsTests.cs)

### Sources

- [RFC 7644, section 3.4.2, Query Resources](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.4.2) (primary source; retrieved 2026-10-24). Listing and filtering of resources.
- [RFC 9865, section 5.2](https://www.rfc-editor.org/rfc/rfc9865.html#section-5.2) (primary source; retrieved 2026-10-24). Providers SHOULD invalidate an actor's cursors after a change in permissions.
