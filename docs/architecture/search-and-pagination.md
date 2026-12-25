# Search and pagination

This page explains how a list or search request runs through the provider. It
covers the checks, the reading of a page, and how a cursor carries a walk from
one page to the next.
[D-036](../decisions/D-036-define-cursor-pagination-rules-left-open-by-rfc-9865.md)
records the rules for counts, totals, cursor errors and permission changes. The
choice of pagination methods is recorded in
[D-008](../decisions/D-008-keep-rfc-7644-index-pagination-next-to-cursors.md),
and the search budgets in
[D-030](../decisions/D-030-limit-searches-with-coordinated-token-buckets.md).
The [architecture overview](../architecture.md) shows where search sits in the
provider.

## Path of a search request

`GET /{Type}`, `GET /` and `POST /.search` on a type or on the root all end in
the same handler. A root search combines the grants and pagination options of
every type it covers.

```mermaid
sequenceDiagram
    accTitle: Search request
    accDescr: A search is authorized, parsed and charged to the search budgets. It then enters admission, reads its cursor, queries one page, checks it, issues the next cursor and verifies the grants again before the response.
    autonumber
    participant C as SCIM client
    participant E as Search endpoint
    participant R as Channel and host resolver
    participant Q as Search rate
    participant A as Admission
    participant K as Cursor service
    participant S as EF search

    C->>E: GET /Users?filter=... or POST /.search
    E->>R: map the caller to its channel, resolve search access per type
    R-->>E: grants, or none (404)
    E->>E: choose pagination method and options
    E->>E: parse filter, sort, count (400 on invalid input, nothing charged)
    opt password filter
        E->>E: URI transport (403, nothing charged)
        E->>E: no comparison grant (400 invalidFilter, nothing charged)
        E->>Q: charge search and candidate budgets per occurrence
        E-->>C: 400 invalidFilter, comparison not supported
    end
    E->>Q: charge the search budgets
    Q-->>E: acquired, wait, or exhausted (429)
    E->>E: other sensitive filter in the URI (403 after the charge)
    E->>A: enter admission
    E->>K: read the cursor of a continuation
    K-->>E: position, or expiredCursor / invalidCursor
    E->>S: query page after the position
    S-->>E: rows, and the exact total or the estimate
    E->>E: check page and total consistency
    E->>K: issue nextCursor (inline or stored reference)
    E->>R: verify grants and cursor epoch before release
    E-->>C: ListResponse
```

Points that are easy to miss:

- **The rate is charged after parsing.** A request that fails parsing is
  rejected with HTTP 400 before any charge. Once charged, the budget stays
  consumed, also when a later check rejects the request.
- **A sensitive filter value in the URI**, other than a password, is rejected
  with HTTP 403 after the search budget was charged. It belongs in the body of a
  `POST /.search`.
- **Password filters** go through the separate candidate admission of
  [D-032](../decisions/D-032-gate-password-equality-searches-by-grant-and-candidate-budgets.md)
  before the ordinary charge. A password literal in the URI gets HTTP 403. A
  caller without the comparison grant gets HTTP 400 `invalidFilter`. Both happen
  before any budget is charged. Otherwise each occurrence is charged to the
  search and candidate budgets. The comparison then also ends in HTTP 400
  `invalidFilter`, because the protected search state of
  [D-035](../decisions/D-035-keep-protected-password-search-state-in-the-ef-store.md)
  is not delivered and the provider supports no comparison.
- **Pairing credentials of devices**, such as `pairingPassKey.key` of the BLE
  extension, are searchable only in a narrow form, shown in the table below.
- **The release check** at the end compares grants, the cursor epoch and the
  device revision once more. A change during the request ends a continuation
  with `invalidCursor` and a first page with HTTP 503. No page is therefore
  released under rights the caller no longer has.

### Pairing credential searches

Every filter or sort on a field of a device pairing schema first needs read
access. The grant and the source scope must allow the BLE schema, the pairing
schema and the field. Credential values also need the device credential query
permission. Otherwise the search returns HTTP 403. The stored values are never
compared in the database:

| Operation on the field | Result |
| --- | --- |
| `pr`, `eq null`, `ne null` | Evaluated from the presence of the value |
| `pairingPassKey.key` compared with a number outside 0 to 999999 that decides the result, for example `eq 1000000` or `ge 0` | Decided without reading the stored key |
| `pairingPassKey.key` compared with a number from 0 to 999999 | HTTP 400 `invalidFilter` |
| Any comparison with a value on another pairing field | HTTP 400 `invalidFilter` |
| `sortBy` on a pairing field that only marks an explicit null | Runs, with field access only |
| `sortBy` on another pairing field, `count=0` without a cursor | Runs, no rows are ordered |
| `sortBy` on another pairing field for a page with rows | HTTP 400 `invalidFilter` |

The format of a supplied key is validated separately when it is written.
Use synthetic values when testing these filters, and keep real pass keys out
of request logs.

## Search budgets

```mermaid
flowchart LR
    accTitle: Search budgets
    accDescr: A registered host gateway decides first. Otherwise the weight of the request is charged to the client, aggregate and candidate partitions, which let the search run, wait, or end with HTTP 429 or 503.
    request(["Search request"]) --> gateway{"Host gateway<br/>registered?"}
    gateway -->|yes| hook{"Gateway accepts?"}
    hook -->|yes| run
    hook -->|no| unavailable
    gateway -->|no| weight["Weight of the request"]
    weight --> partitions["Exchange state of the client,<br/>aggregate and candidate partitions"]
    partitions --> decision{"Decision"}
    decision -->|acquired| run(["Run the search"])
    decision -->|waiting| recheck["Reauthorize, wait for credit"]
    recheck --> partitions
    decision -->|exhausted| tooMany(["429"])
    partitions -->|"state unreadable or<br/>coordination unavailable"| unavailable(["503"])
```

The partitions are exchanged atomically through `IScimSearchRateStorage`; the
EF implementation keeps them in `ScimSearchRateState`, so every host of an
installation shares the same budget. The configuration is described in
[Limit the rate of SCIM searches](../guides/search-rate.md).

## How a cursor is built

A cursor names the position after the last returned resource, the search it
belongs to and the authorization it was issued under. The client never sees
these values in clear.

```mermaid
flowchart TB
    accTitle: Cursor construction
    accDescr: The position, the search and the authorization are protected as one envelope. A small envelope travels in the token. A large one is stored, and the token carries a reference. Both keep an issuer proof.
    page(["Page read"]) --> envelope["Envelope:<br/>binding digest of tenant, source, actor and search,<br/>authorization revision, expiry, position, count binding"]
    envelope --> protect["Protect with Data Protection<br/>purpose Doka.Scim.Search.Cursor.v1"]
    protect --> fits{"Fits the token budget<br/>and grant allows inline?"}
    fits -->|yes| inline["Inline token dsc2. plus protected payload"]
    inline --> proof(["Issuer proof kept in ScimCursorReferences"])
    fits -->|no| reference["Random reference key<br/>full state stored in ScimCursorReferences"]
    reference --> wire["Token with the reference"]
    wire --> proof
```

An inline cursor carries its whole position in the token. Issuing it still needs
the store. The provider keeps a proof in `ScimCursorReferences` that this
installation issued tokens with the current key. With it, the provider can tell
a forged token from its own token that it can no longer read. With ASP.NET Core
Data Protection keys the proof is shared per key and source and is only
extended. With a protection provider whose key cannot be read from the payload,
it is one row per token. Plan the store, its availability and its cleanup for
every cursor walk. Large states, and grants that set `ReferenceOnly`, store the
position itself as a reference. Saving a reference also removes expired
references, so the table does not grow with old walks. Protection with Data
Protection is recorded in
[D-034](../decisions/D-034-protect-cursor-state-and-temporary-secrets-with-data-protection.md).

A count-only cursor request (`count=0` or a negative `count`) returns no rows
but a `nextCursor` whenever matches exist. A continuation repeats the `count=0`,
as RFC 9865 section 2 requires, and again returns only the total and a
`nextCursor`. Without a host search grant the authorization revision includes
the fields the caller may read. A changed read right therefore ends the cursors
issued before it with `invalidCursor`. A withdrawn operation right ends the walk
with the ordinary HTTP 403 or 404, as
[D-042](../decisions/D-042-search-the-whole-inventory-when-the-host-passes-no-search-grant.md)
records.

## How a continuation is checked

```mermaid
flowchart TB
    accTitle: Cursor check of a continuation
    accDescr: A cursor must unprotect and match the caller, the search, the authorization revision, its lifetime and the count binding. Each failed check has its own SCIM error.
    token(["Cursor from the client"]) --> decode{"Well formed and<br/>unprotects?"}
    decode -->|no| invalid(["400 invalidCursor"])
    decode -->|"issued here, key not readable"| unavailable(["503"])
    decode -->|yes| binding{"Same tenant, source,<br/>actor and search?"}
    binding -->|no| invalid
    binding -->|yes| revision{"Authorization revision<br/>may continue?"}
    revision -->|no| invalid
    revision -->|yes| expiry{"Expired?"}
    expiry -->|"yes, binding and count match"| expired(["400 expiredCursor"])
    expiry -->|"yes, otherwise"| invalid
    expiry -->|no| count{"Same count binding?"}
    count -->|no| invalidCount(["400 invalidCount"])
    count -->|yes| continue(["Read the next page"])
```

`expiredCursor` is given only when the cursor is proven to be the caller's own
and its lifetime is the only defect. Every other unusable cursor is
`invalidCursor`, so the answer never tells a caller whether a foreign or forged
cursor once existed.

## Read a page

The page query runs inside the authorized scope:

- The filter becomes a LINQ predicate over the resource and attribute tables.
- Strings with `caseExact: false`, such as `userName`, are ordered without
  regard to case by the Unicode Collation Algorithm. Strings with
  `caseExact: true` and references follow the
  [order the host selects](../guides/database-adapters.md#select-the-order-of-case-exact-strings),
  by default the code point order.
- A cursor continues with a keyset seek after the sort key of the previous
  page; an index page skips to its offset.
- Over HTTP every page asks for the total, because the list response carries
  `totalResults`. Without a `CursorEstimator` on the grant the store counts all
  matches exactly, on deep cursor pages as well. The keyset seek bounds the cost
  of reaching the page, not the cost of the count. With an estimator a cursor
  page carries a qualified estimate or a qualified unknown total instead.
  `RequireCursorTotal` decides whether a missing total fails the page with HTTP
  503. A first cursor page without a next page holds every match, so it reports
  the number of its rows.
- An empty page behind a `previousCursor` carries a `nextCursor` to the first
  match while matches remain.
- A result set above the configured limit is rejected with `tooMany`.

Before the response is written, the page is checked for duplicate or
inconsistent rows. The first cursor page must also agree with the exact total. A
page that fails the check is not released.

## Cursor reference states

```mermaid
stateDiagram-v2
    accTitle: Cursor reference states
    accDescr: A stored reference can be read repeatedly, expires with its lifetime and is removed when a later reference is saved.
    [*] --> Stored: page issued with a reference
    Stored --> Stored: continuation reads it
    Stored --> Expired: lifetime ends
    Expired --> [*]: removed by the next reference save
```

A stored reference is not deleted when it is used, because a client may repeat
a continuation. It ends with its lifetime.

## Tests of the critical transitions

Each row names one test of the normal case and one of the abort case, as class
and method.

| Transition | Normal case | Abort case |
| --- | --- | --- |
| Search authorization | `ScimIdentityJourneyTests.GetUsers_ManagerDisplayFilter_CountsAndPagesOnlyGrantedTargets` | `ScimSearchHttpTests.List_ScopeRestrictedFilterOrSortOnAnUnreadableField_IsForbiddenWithoutATotal` |
| Search budget | `ScimSearchRateTests.Search_RestartedHostAfterTheWeightIsEarnedAgain_Returns200` | `ScimSearchRateTests.Search_RequestBeyondTheClientBudget_Returns429` |
| Cursor construction | `ScimSearchHttpTests.List_ReferenceCursorPageWithoutACondition_StoresANewCursorReference` | `ScimSearchHttpTests.RootSearch_GroupCursorBudgetBelowOneCursor_Returns503WithoutANextCursor` |
| Cursor check | `ScimCursorSettingChangeTests.Search_CursorUnderAnEqualButNewGrant_ReturnsTheNextPage` | `ScimCursorSettingChangeTests.Search_CursorIssuedBeforeASettingChanged_Returns400InvalidCursor` |
| Cursor lifetime | `ScimSearchCursorTests.ReadAsync_AcceptedRevisionExtension_ReturnsTheOriginalPosition` | `ScimSearchHttpTests.Search_ContinuationAfterTheCursorExpired_IsRejectedAsExpiredCursor` |
