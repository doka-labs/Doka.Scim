---
id: D-008
status: implemented
date: 2026-12-17
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Pagination methods of SCIM searches and their database access"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-008 -- Keep RFC 7644 index pagination next to cursors

## Context and Problem Statement

RFC 7644 defines index-based pagination: a client asks for a page with
`startIndex` and `count`, and the provider returns the results from that
1-based position. RFC 9865 adds cursor-based pagination with an opaque
continuation. Deep offset pages make the database count past every earlier
result, which is why database access for large or deep pages should use the
sort key of the previous page instead of an offset. Which pagination methods
does the provider offer, and how does each reach the database?

## Decision Drivers

- Clients that implement only RFC 7644 can page through every collection.
- A client that does not choose a method gets the method with bounded cost
  per page.
- Each client binding can restrict the methods a client may use.
- A page has a unique order, so no resource appears twice or is skipped
  between pages of the same method.

## Considered Options

- Cursor pagination by default, index pagination available per binding
- Index pagination only
- Cursor pagination only

## Decision Outcome

Chosen option: "Cursor pagination by default, index pagination available per
binding", because it serves RFC 7644 clients as the standard requires, while a
request without pagination parameters pages by cursor, whose database access
continues from the sort key of the previous page.

### Consequences

- Good, because a request with `startIndex` is answered as RFC 7644 defines
  it, and a request with a cursor as RFC 9865 defines it.
- Good, because `ScimSearchOptions.AllowOffset`, `AllowCursor` and
  `DefaultMethod` let a host restrict a client binding to one method.
- Good, because cursor pages read the next rows from an index on the inventory
  and the sort key instead of counting past earlier results.
- Bad, because an index page reaches the database as an offset (`Skip`), so the
  cost of a page grows with its `startIndex`; `MaximumPageSize` caps the page
  size but not the depth.

### Confirmation

- `tests/Doka.AspNetCore.Scim.Tests/Search/ScimCursorPaginationTests.DefaultMethod.cs`
  shows that a request without pagination parameters is served by cursor
  unless the host chooses index as the default, and that an explicit cursor
  request is still served when index is the default.
- The RFC conformance view lists the statements of RFC 7644 section 3.4.2.4
  and RFC 9865 with the tests referenced for them.

## Pros and Cons of the Options

### Cursor pagination by default, index pagination available per binding

- Good, because both RFC pagination contracts are available.
- Good, because the default method reaches each page without reading past
  earlier results; the total count stays a separate cost, an exact count
  unless the host configures a cursor estimator.
- Bad, because deep index pages stay expensive for clients that request them.

### Index pagination only

- Good, because it is the method every SCIM 2.0 client knows.
- Bad, because every deep page counts past all earlier results.
- Bad, because concurrent changes can shift results between pages.

### Cursor pagination only

- Good, because every page continues from the sort key of the previous one.
- Bad, because clients that implement only RFC 7644 could not page at all,
  although RFC 7644 defines index pagination for SCIM service providers.

## More Information

The search options and their defaults are described in
[hosting.md, Search authorization and continuation](../hosting.md#search-authorization-and-continuation).

### Re-evaluation Triggers

- A supported client starts requesting deep index pages often enough that their
  cost becomes visible in operation.
- A database adapter offers an offset access that does not count past earlier
  rows.

### Decision History

- 2026-12-11: Decision recorded with status proposed.
- 2026-12-11: The record describes the existing pagination design, which
  deviates from the general preference for sort-key paging because RFC 7644
  defines index pagination.
- 2026-12-11: Status changed from proposed to accepted.
- 2026-12-11: Acceptance given by Dominic Kalkbrenner in the review of the repository standards.
- 2026-12-15: Retrieval dates added to the sources; the decision is unchanged.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.

### Implementation References

- [src/Doka.Scim.Protocol/Search/ScimSearchOptions.cs](../../src/Doka.Scim.Protocol/Search/ScimSearchOptions.cs)
- [src/Doka.Scim.Protocol/Search/ScimSearchRequest.cs](../../src/Doka.Scim.Protocol/Search/ScimSearchRequest.cs)
- [src/Doka.EntityFrameworkCore.Scim/Queries/ScimIdentitySearchRun.Projection.cs](../../src/Doka.EntityFrameworkCore.Scim/Queries/ScimIdentitySearchRun.Projection.cs)
- [src/Doka.EntityFrameworkCore.Scim/Queries/ScimRestrictedSortPage.cs](../../src/Doka.EntityFrameworkCore.Scim/Queries/ScimRestrictedSortPage.cs)

### Sources

- [RFC 7644, section 3.4.2.4, Pagination](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.4.2.4) (primary source; retrieved 2026-10-24). Defines `startIndex` and `count` as 1-based index pagination.
- [RFC 9865, Cursor-Based Pagination of System of Cross-domain Identity Management (SCIM) Resources](https://www.rfc-editor.org/rfc/rfc9865.html) (primary source; retrieved 2026-10-24). Defines the cursor and its continuation.
