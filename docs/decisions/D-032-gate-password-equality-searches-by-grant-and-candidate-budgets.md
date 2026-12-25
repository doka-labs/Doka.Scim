---
id: D-032
status: accepted
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Authorization, counting and budgets of SCIM filters that compare the password attribute"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-032 -- Gate password equality searches by grant and candidate budgets

## Context and Problem Statement

RFC 7643 section 4.1.1 describes `password` as a means to set, replace or
compare a password. The comparison is a filter for equality such as
`password eq "x"`. Each such filter tests a candidate password against every
reachable user, so it can be used to guess passwords at scale. The general
search budgets of
[D-030](D-030-limit-searches-with-coordinated-token-buckets.md) count requests,
not the number of candidate passwords a request carries.

Who may compare passwords through a filter, and how is the number of
candidates bounded?

## Decision Drivers

- Password comparison is never a side effect of read, write, filter or
  administration rights.
- Every candidate password counts, however it is spread over requests, pages,
  methods and filter shapes.
- The bound holds across the whole installation and cannot be reset by
  restarts, new credentials or extra replicas.
- A refusal never reveals whether a candidate would have matched.

## Considered Options

- Explicit comparison grant plus separate candidate budgets per occurrence
- Count password filters as ordinary searches under the general budgets

## Decision Outcome

Chosen option: "Explicit comparison grant plus separate candidate budgets per
occurrence", because a password comparison then needs a grant of its own. Every
candidate draws on a budget sized for guessing, independent of the general
search traffic.

The provisions of this decision are:

- No identity receives the comparison grant automatically. The host assigns it
  explicitly to an authenticated identity within its tenant, source and
  attribute scope. General read, write, filter, password-setting or
  administration rights do not imply it. HTTP, local and every further cursor
  page check the grant that is current; an old cursor does not replace it.
- A password comparison in a query string returns HTTP 403 even for a
  permitted actor, so the candidate never appears in a URL.
- Every syntactic password candidate in the complete schema-resolved filter
  counts one unit per admitted call, before optimization and before password
  preparation. Equal candidates, AND, OR, NOT, repetitions, further pages, GET
  and POST, cursor and offset, `count=0` and local calls all count. The number
  of users and internal SQL subqueries do not multiply the unit. There is no
  discount by result.
- The provider supports no password comparison until the search state of
  [D-035](D-035-keep-protected-password-search-state-in-the-ef-store.md) is
  delivered. A comparison in a search body then returns HTTP 400 with
  `invalidFilter`. A caller without the grant receives that answer before any
  charge, a caller with the grant after it.
- Candidates draw on their own token buckets in addition to the general search
  budgets. Per client the capacity is 100 units with 10 units per minute. For
  the installation it is 100 units with 100 units per minute. Each value is
  configurable. The installation reserve is 100 in total, not per client, and
  there is no bonus for restarts, aliases, new credentials or replicas.
- The general search budgets are defined in
  [D-030](D-030-limit-searches-with-coordinated-token-buckets.md).
- Admission logs tenant, source, actor, number of occurrences and the outcome,
  never the candidate.

### Consequences

- Good, because password guessing through filters is bounded per client and
  for the installation, independent of other search traffic.
- Good, because a candidate never appears in URLs, logs or stored rows.
- Bad, because the comparison itself is deferred and not delivered; the
  grant and the budgets guard a feature the provider does not support yet.
- Bad, because hosts that need password comparison have to manage one more
  grant and its budgets.

### Confirmation

Checks already performed by the tests in
`tests/Doka.AspNetCore.Scim.Tests/SearchRate`:

- `ScimSearchRateTests.Passwords` returns HTTP 400 `invalidFilter` for a
  comparison without the grant, under the default policy even with full field
  access. It returns HTTP 403 after the field grant was withdrawn.
- `ScimSearchRateTests.Candidates` returns HTTP 403 for a comparison in a query
  string, even for a permitted actor.
- `ScimSearchRateTests.Candidates` and `.CandidateBudget` admit comparisons
  within the candidate budget and return HTTP 400 `invalidFilter` for them. They
  return HTTP 429 beyond it and for another client after the shared reserve was
  spent. They count repeated candidates on another host against the shared
  budget and keep the plain search budget apart.
- `ScimPasswordCandidatesTests` counts the core password equality occurrences
  of a filter and ignores password filters on groups.
- The tests show that no candidate literal is stored or logged.

Deferred: the comparison itself. RFC 7643 section 4.1.1 names comparison as
an intended use of `password` but sets no duty, and its delivery was
deferred on 2026-12-18. It needs the production password equality index.

## Pros and Cons of the Options

### Explicit comparison grant plus separate candidate budgets per occurrence

- Good, because the cost follows the number of guesses, not the number of
  requests.
- Bad, because the provider needs separate ledgers next to the general search
  budgets.

### Count password filters as ordinary searches under the general budgets

- Good, because no extra grant or budget would be needed.
- Bad, because one request with many OR-ed candidates would cost one unit, so
  the general budgets would allow thousands of guesses per minute.

## More Information

The candidate options are described in
[Budget password equality candidates](../guides/search-rate.md#budget-password-equality-candidates).
How verifiers are stored is recorded in
[D-014](D-014-derive-argon2id-password-verifiers-with-bouncycastle.md).

### Re-evaluation Triggers

- The production password equality index is implemented and qualified.
- A supported client needs password comparison at a higher rate.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner on 2026-10-31 as closed decisions
  of the project specification. They cover the comparison grant, the candidate
  counting and budgets, and the shared cursor and offset budgets.
- 2026-12-20: The comparison is recorded as deferred since 2026-12-18; the
  record no longer describes an HTTP 503 answer as its contract.
- 2026-12-22: A comparison in a search body returns HTTP 400 `invalidFilter`,
  because the provider does not support it. It replaces HTTP 403 without the
  grant and HTTP 503 with it.
- 2026-12-24: The rule on the general budgets of cursor and offset searches
  stands in D-030 alone. Behavior is unchanged.

### Implementation References

- [src/Doka.Scim.Protocol/SearchRate/ScimPasswordCandidateAdmission.cs](../../src/Doka.Scim.Protocol/SearchRate/ScimPasswordCandidateAdmission.cs)
- [src/Doka.Scim.Protocol/SearchRate/ScimSearchRateOptions.cs](../../src/Doka.Scim.Protocol/SearchRate/ScimSearchRateOptions.cs)
- [tests/Doka.AspNetCore.Scim.Tests/SearchRate](../../tests/Doka.AspNetCore.Scim.Tests/SearchRate)

### Sources

- [RFC 7644, section 3.4.2.2, Filtering](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.4.2.2) (primary source; retrieved 2026-10-24). Filter syntax that can name `password`.
- [RFC 7644, section 3.12, HTTP Status and Error Response Handling](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.12) (primary source; retrieved 2026-12-22). Table 9: `invalidFilter` also covers "the specified attribute and filter comparison combination is not supported".
- [RFC 7643, section 4.1.1, Singular Attributes](https://www.rfc-editor.org/rfc/rfc7643.html#section-4.1.1) (primary source; retrieved 2026-10-24). `password` is used to set, replace or compare a password by an equality filter.
