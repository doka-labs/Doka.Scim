---
id: D-036
status: implemented
date: 2026-12-26
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Page consistency, cursor errors, cursor validity after permission changes, count and start index limits, total results and published pagination details"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-036 -- Define cursor pagination rules left open by RFC 9865

## Context and Problem Statement

RFC 7644 section 3.4.2.4 fixes the basic index rules. A `startIndex` below 1
counts as 1, a negative `count` as 0. A `count=0` returns only `totalResults`.
RFC 9865 adds cursors but leaves several cases open:

- whether the pages of one cursor walk see a snapshot of the result set or its
  current state;
- when a provider answers `expiredCursor` and when `invalidCursor`. The RFC asks
  for detection of forged cursors as `invalidCursor`. It also asks for errors
  that do not disclose the underlying data or the nature of an authorization
  failure;
- what a permission change does to running cursors. Section 5.2 says providers
  SHOULD invalidate an actor's cursors after a change in permissions. They may
  instead keep them with updated metadata;
- whether a cursor page must report `totalResults`, and whether an estimate is
  allowed;
- how a count-only cursor request fits section 2, which requires `nextCursor`
  in every paged response except the last page;
- which optional pagination details `/ServiceProviderConfig` publishes.

A cursor of the provider carries a search binding, an authorization revision
and the sort key of the last returned resource.

Which rules does the provider apply?

## Decision Drivers

- No page ever shows a resource or a sort position the caller may no longer
  read.
- Pages stay cheap: no result set has to be kept per cursor.
- A client learns that its cursor merely expired only when that is proven. The
  error therefore never reveals whether a foreign or forged cursor once existed.
- The same request gives the same result by GET and by POST search.
- Counts are exact unless the host explicitly allows something else, and an
  unknown total is never reported as zero.
- Discovery describes the effective contract of the caller, not a global
  guess.

## Considered Options

- Live keyset pages that end on permission changes
- Snapshot result sets per cursor
- Live keyset pages that survive permission changes

## Decision Outcome

Chosen option: "Live keyset pages that end on permission changes", because
each page then reflects current authorization and data without a stored result
set. A cursor never carries a position computed under rights the caller no
longer has. The expiry error is given only to the caller it belongs to.

The provisions of this decision are:

- By default every page reads the authorized inventory current at its execution,
  starting after the sort key of the previous page. A host can supply a
  qualified view through `IScimSearchConsistency`. A resource created behind the
  position appears on a later page, a deleted one disappears. A deleted anchor
  still lets the walk continue with the following resource.
- A cursor that verifies, matches its binding and whose only defect is its
  elapsed lifetime returns HTTP 400 `expiredCursor`.
- A tampered, foreign, wrongly bound or invalidated cursor returns HTTP 400
  `invalidCursor`, also when it has expired as well.
- A recognized relevant change of the caller's permissions invalidates its
  existing cursors in the affected context, including an extension of rights.
  This is the default RFC 9865 section 5.2 asks for with SHOULD.
- `ScimSearchGrant.RetainAfterAuthorizationChange` selects the alternative
  that section 5.2 allows. A cursor survives a permission change, and every
  later page, `totalResults` and other result metadata follow the caller's
  current permissions. Each page is authorized again, as section 5.2 requires
  with MUST. A host can also keep cursors only for a proven pure extension.
- A missing `count` uses the default page size. An explicit `count=0` or a
  negative `count` returns no resources and the total. A negative
  `startIndex` counts as 1. A requested `count` binds, the provider may
  return fewer resources, and GET and POST search are equivalent.
- A cursor request with `count=0` or a negative `count` returns a `nextCursor`
  whenever matches exist. A continuation repeats the original `count` unchanged,
  also a negative one, and again returns the total and a `nextCursor`. Another
  value returns HTTP 400 `invalidCount`, even when both values select no rows.
  RFC 9865
  section 2 allows omitting `nextCursor` only when no more pages exist, and
  RFC 7644 section 3.4.2.4 does not forbid it.
- An empty page that a `previousCursor` leads to carries a `nextCursor` while
  matches remain or the total is unknown. That cursor starts at the first
  match. RFC 9865 section 2 allows a missing `nextCursor` only on the last page.
- `totalResults` is the exact number of authorized matches before pagination on
  index and cursor pages. A host can allow a qualified estimate for cursor pages
  through `CursorEstimator`. An unknown total of that estimator or of a host
  view is omitted, never reported as zero. `RequireCursorTotal` refuses such a
  page instead. An error is not reported as an unknown total. A first cursor
  page without a next page holds every match. It reports the number of its rows,
  not the estimate.
- `/ServiceProviderConfig` publishes the effective `defaultPaginationMethod`,
  `defaultPageSize`, `maxPageSize` and `cursorTimeout` for the caller's
  context by default; each can be omitted explicitly. Values that differ by
  context are never published as false global values.

### Consequences

- Good, because authorization changes take effect on the next page.
- Good, because the provider stores no result set per cursor.
  [D-034](D-034-protect-cursor-state-and-temporary-secrets-with-data-protection.md)
  defines what it stores for a cursor.
- Good, because the expiry error leaks nothing about cursors of other callers.
- Good, because count-only requests, negative values and totals behave the
  same on every route, and clients never mistake an unknown total for an
  empty result.
- Good, because discovery never advertises limits that do not apply to the
  caller.
- Bad, because a walk can miss or repeat a resource that moves across the
  position when data changes during the walk. This holds for any live keyset.
- Bad, because a client cannot tell a revoked cursor from a forged one.
- Bad, because widening a client's rights ends its running cursor unless the
  host selects retention.
- Bad, because a host that selects retention lets a walk continue from a
  position computed under the old rights.
- Bad, because without a cursor estimator every cursor page counts all
  matches exactly. An estimator removes that count but yields estimated or
  qualified unknown totals. A configured limit of matching resources is still
  checked with a query of its own.

### Confirmation

Checks already performed by the test suites:

- `ScimSearchHttpTests.CursorWalks` continues after a deleted anchor with the
  following resource in both directions. It deletes every resource before the
  anchor and follows the `nextCursor` of the empty page to the first match.
- `ScimSearchCursorTests` reports the expiry of an expired cursor with its
  original binding. It hides the expiry as `invalidCursor` for a foreign binding
  or a rejected revision extension. It rejects a tampered token as invalid and
  accepts a continuation whose revision extension the host accepted.
- `ScimSearchHttpTests.Grants` rejects a continuation as `invalidCursor` after
  a field policy change, a revoked manager display grant or a lifted object
  restriction.
- `ScimSearchRequestTests` treats a negative `startIndex` as 1, keeps zero and
  negative `count` apart in the binding, and maps an out-of-range negative
  count to zero; `ScimQueryResponseTests` returns only the total for zero or
  negative `count` and a zero total for a filter without matches.
- `ScimSearchHttpTests.CursorCounts` omits the total under an unknown-total
  policy. It returns the estimate for count-only requests and for pages with a
  next page. It returns the exact total for offset pages, empty results and
  complete first cursor pages.
- `ScimServiceCapabilitiesTests.Pagination` publishes the default method, page
  sizes and cursor timeout and rejects values outside their ranges.

- `ScimSearchCursorRightsTests` narrows the rights during a cursor walk.
  With `RetainAfterAuthorizationChange` the next page omits the withdrawn
  field and reports `totalResults` under the new rights. Without the option
  it returns `invalidCursor`.
- `ScimSearchCursorRightsTests` returns `totalResults` and a `nextCursor` for
  a `count=0` cursor request with matches. Continuing that cursor repeats
  `count=0`, because RFC 9865 section 2 requires identical parameters. It
  returns the total and a `nextCursor` again; without matches no `nextCursor`
  is returned.

## Pros and Cons of the Options

### Live keyset pages that end on permission changes

- Good, because every page is authorized and current, without a stored result
  set.
- Good, because a sort position computed from an attribute the caller may no
  longer read is never used again.
- Bad, because results may shift between pages while data changes, and a
  permission change forces the client to start over.

### Snapshot result sets per cursor

The first page stores the ordered identifiers of all matches. Point-in-time
searches of search engines and some directory servers work this way. Later pages
read the next slice and authorize each resource again.

- Good, because a walk sees one stable result set and an exact total from the
  snapshot without a new count query.
- Good, because concurrent changes cannot make a resource appear twice or be
  skipped.
- Bad, because storage grows with every open cursor and its result size, and
  must be cleaned up after the cursor timeout on every engine.
- Bad, because the snapshot still holds resources that were deleted or left
  the filter, so pages either shrink below `count` or show stale membership.
- Bad, because the stored order was computed under the rights at the start of
  the walk.

### Live keyset pages that survive permission changes

RFC 9865 section 5.2 allows keeping cursors after a permission change and
updating their metadata.

- Good, because a client is not interrupted when its rights change, which
  matters for long exports.
- Good, because every page is still authorized at execution.
- Bad, because the cursor's position and sort order were derived from values
  under the old rights; continuing after a withdrawal reveals where hidden
  resources sorted.
- Bad, because the provider would have to decide per change whether the old
  position is still safe. This is the unclear case the SHOULD of section 5.2
  avoids.

## More Information

The pagination methods and their default are recorded in
[D-008](D-008-keep-rfc-7644-index-pagination-next-to-cursors.md); cursor
protection in
[D-034](D-034-protect-cursor-state-and-temporary-secrets-with-data-protection.md).

### Re-evaluation Triggers

- A supported client requires snapshot consistency across pages by default.
- A revision of RFC 9865 changes the error semantics or the relation of
  `count=0` and `nextCursor`.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner as closed decisions of
  the project specification, on page consistency, cursor errors, permission
  changes, counts, totals and published details, before implementation.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-20: A count-only cursor request returns a nextCursor whenever matches
  exist, as RFC 9865 section 2 requires; the earlier text omitted it.
- 2026-12-20: Invalidation stays the default, and RetainAfterAuthorizationChange
  is the alternative RFC 9865 section 5.2 allows, with metadata under the
  current permissions. The nextCursor change and the retention test are
  pending.
- 2026-12-21: The nextCursor of count-only cursor requests and the retention
  after permission changes are implemented with their tests.
- 2026-12-21: The count-only cursor no longer claims a first-match start. A
  continuation repeats count=0 as RFC 9865 section 2 requires.
- 2026-12-24: An empty backward page carries a nextCursor to the first match.
  A complete first cursor page reports its row count instead of the estimate.
- 2026-12-24: Cursor pages report the exact total by default; the earlier
  text said the opposite. The host view and the stored state are named
  correctly. Behavior is unchanged.
- 2026-12-26: A continuation repeats the original count, not `count=0` after a
  negative one. The record names the limit check that remains with an estimator.
  Behavior is unchanged.

### Implementation References

- [src/Doka.Scim.Protocol/Search/ScimSearchCursors.cs](../../src/Doka.Scim.Protocol/Search/ScimSearchCursors.cs)
- [src/Doka.Scim.Protocol/Search/ScimSearchRequest.cs](../../src/Doka.Scim.Protocol/Search/ScimSearchRequest.cs)
- [src/Doka.Scim.Protocol/Search/ScimSearchOptions.cs](../../src/Doka.Scim.Protocol/Search/ScimSearchOptions.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Search/ScimSearchCursorTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Search/ScimSearchCursorTests.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Search/ScimSearchHttpTests.CursorWalks.cs](../../tests/Doka.AspNetCore.Scim.Tests/Search/ScimSearchHttpTests.CursorWalks.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Search/ScimSearchHttpTests.CursorCounts.cs](../../tests/Doka.AspNetCore.Scim.Tests/Search/ScimSearchHttpTests.CursorCounts.cs)
- [src/Doka.Scim.Protocol/Search/ScimSearchGrant.cs](../../src/Doka.Scim.Protocol/Search/ScimSearchGrant.cs)
- [src/Doka.Scim.Protocol/Search/ScimSearchOperation.Page.cs](../../src/Doka.Scim.Protocol/Search/ScimSearchOperation.Page.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Search/ScimSearchCursorRightsTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Search/ScimSearchCursorRightsTests.cs)

### Sources

- [RFC 9865, Cursor-Based Pagination of System of Cross-domain Identity Management (SCIM) Resources](https://www.rfc-editor.org/rfc/rfc9865.html) (primary source; retrieved 2026-10-24). `expiredCursor` and `invalidCursor` in section 2.1, `totalResults` and pagination details, invalidation after permission changes, forged cursors and non-disclosing errors in section 5.2.
- [RFC 7644, section 3.4.2.4, Pagination](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.4.2.4) (primary source; retrieved 2026-10-24). A `startIndex` below 1 is 1, a negative `count` is 0, and `count=0` returns only `totalResults`.
