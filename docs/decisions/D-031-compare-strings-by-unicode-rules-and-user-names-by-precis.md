---
id: D-031
status: implemented
date: 2026-12-23
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Equality, ordering and substring matching of string, userName and binary values in filters, uniqueness and sorting"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-031 -- Compare strings by Unicode rules and user names by PRECIS

## Context and Problem Statement

RFC 7643 says `caseExact` decides whether string comparisons consider case. RFC
7644 asks for lexicographic ordering and "Unicode alphabetic sort order" without
naming an algorithm. RFC 7644 section 5 binds `userName` to the PRECIS rules of
RFC 7613, which RFC 8265 obsoletes. RFC 7644 defines `co`, `sw` and `ew` for
strings and leaves their meaning for binary values open. Database collations
differ between engines and cannot be relied on for the same result everywhere.

Which comparison and ordering form does the provider use for strings,
`userName` and binary values?

## Decision Drivers

- The same filter, uniqueness check and sort give the same result on every
  supported database engine.
- Case-insensitive comparison treats canonically equivalent text as equal,
  including full case folding, without folding compatibility characters.
- `userName` follows the PRECIS rules the SCIM RFCs point to, and a stored
  name keeps the code points the client sent.
- Binary filters compare data, not its Base64 spelling.
- A client that expects one of the two common readings of case-sensitive order
  can be served without a change to the provider.

## Considered Options

- Unicode canonical caseless matching, a provider-defined order and PRECIS
  UsernameCaseMapped computed by the provider
- Database collations of each engine

## Decision Outcome

Chosen option: "Unicode canonical caseless matching, a provider-defined order
and PRECIS UsernameCaseMapped computed by the provider", because the provider
then computes the comparison keys itself. Every engine stores and compares the
same keys.

The provisions of this decision are:

- `caseExact: false` compares by Unicode canonical caseless matching (D145);
  `caseExact: true` compares by code point identity.
- `caseExact: false` strings are ordered by the Unicode Collation Algorithm
  with the default table (DUCET) without tailoring. The keys use the comparison
  form and the identical level; the unchanged scalar sequence breaks ties.
- `caseExact: true` strings and references are ordered by code point, for
  example `A B C a b`. The host can select the Unicode Collation Algorithm
  instead with `UseScimTextOrder`, for example `a A b B C`.
- The selected order applies to sorting and to `gt`, `ge`, `lt` and `le`.
  Equality, uniqueness and substring matching do not depend on it.
- Both orders are Doka readings of "lexicographic" and "case-sensitive Unicode
  alphabetic sort order". RFC 7644 names no algorithm for them. RFC 4517
  section 4.2.5 orders case-exact LDAP strings by code point.
- The order is valid for the whole database, which records it. A host with
  another order receives HTTP 503 on searches and writes.
- `RebuildTextOrderAsync` rewrites all stored sort keys in one transaction.
  Cursors issued in the previous order are invalid afterwards.
- `userName` is compared, checked for uniqueness, selected and sorted by the
  UsernameCaseMapped profile of RFC 7613, which RFC 7644 section 5 names. A
  value that does not conform returns HTTP 400 `invalidValue`. The stored value
  keeps the submitted code points. UsernameCasePreserved is not offered.
- The IdentifierClass rules apply to each userpart. RFC 7613 section 3.1 defines
  a user name as a space-separated sequence of userparts. They each consist of
  IdentifierClass code points.
- The case mapping uses the Unicode toLowerCase operation. RFC 7613 section
  3.2.2 (lines 378-383) requires uppercase and titlecase characters to be mapped
  to lowercase. It only prefers Unicode Default Case Folding. RFC 8265, which
  obsoletes RFC 7613, prefers toLowerCase (appendix A, lines 1392-1410). Names
  such as "Strasse" with a sharp s and "strasse" therefore stay distinct. The
  same holds for a word with a final sigma and the same word with a medial
  sigma.
- A `co`, `sw` or `ew` filter on `userName` searches the prepared resource key
  with a separately transformed fragment. The transformation applies width
  mapping, Unicode lower case and NFC. It works without full name validation of
  the fragment, without trimming and without a D145 fallback.
- `co`, `sw` and `ew` on binary values compare the decoded contiguous byte
  sequence, byte prefix and byte suffix.

### Consequences

- Good, because results do not depend on the collation of the database.
- Good, because names in different scripts and normalization forms compare as
  users expect, while compatibility variants stay distinct.
- Good, because a client that searches part of a user name finds it under the
  same preparation as the full name.
- Bad, because the provider stores and indexes its own comparison keys next to
  the values, which costs space and write time.
- Bad, because a change of the case-exact order rewrites the sort keys of the
  whole database.
- Bad, because names that only full case folding would equate, such as a
  sharp s and "ss", stay distinct user names.

### Confirmation

Checks already performed by the test suites:

- `ScimStringComparisonTests` gives fold-equivalent texts the same key under
  `caseExact: false` and different keys under `caseExact: true`. It keeps
  compatibility width and accent variants distinct and orders canonically
  equivalent texts by their original scalars.
- `ScimTextOrderSpecification` sorts, filters and pages in both orders, rejects
  a host with another order and converts stored keys. It passed on SQLite,
  MariaDB, MySQL, PostgreSQL and SQL Server in CI run 51197360004 of
  2026-12-23.
- `ScimTextOrderConcurrentWriteSpecification` lets writers of different orders
  and a conversion overlap and finds the keys of one order only.
- `ScimStringSortTests` sorts case-exact values over HTTP in both orders.
- `ScimFilterEvaluatorTests` applies the configured order to case-exact text
  only. It matches a user name definition reused in an extension by full case
  folding. It does not match names that differ outside the PRECIS case mapping.
  It matches a fragment including a space.
- `ScimUserNamePreparationTests` builds width-folded, lower-case, composed keys
  for valid names, rejects invalid names without echoing them, and builds
  fragment keys with independent context.
- `ScimBinaryValueTests` matches an `ew` filter spelling a byte suffix
  against the decoded octets.
- `ScimIdentityJourneyTests.UserName` covers equivalent and distinct
  international names and their searches over HTTP.

## Pros and Cons of the Options

### Unicode canonical caseless matching, a provider-defined order and PRECIS UsernameCaseMapped computed by the provider

- Good, because every comparison form is defined by a Unicode or IETF
  specification.
- Good, because the same keys serve filters, uniqueness and sorting.
- Bad, because the keys depend on the Unicode version of the provider, so an
  upgrade of that version needs a key rebuild.

### Database collations of each engine

- Good, because the database would compare without extra columns.
- Bad, because collations differ between engines and versions, so the same
  request would return different results on SQLite, PostgreSQL, MariaDB and
  SQL Server.

## More Information

The case characteristics of the individual attributes are recorded in
[D-022](D-022-resolve-conflicting-characteristics-of-the-core-schemas.md).

### Re-evaluation Triggers

- RFC 7644 is updated to name RFC 8265 or another PRECIS profile.
- A new Unicode version changes keys of stored values.
- A supported client needs tailored collation for a language.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner as closed decisions of the project
  specification. The binary substring rule was accepted on 2026-10-31. The
  string comparison, the `userName` profile and the fragment search followed on
  2026-11-03.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-21: The basis on erratum 5479 is replaced, as D-058 requires. The
  userpart rule follows from RFC 7613 section 3.1. The toLowerCase case mapping
  meets the MUST of RFC 7613 section 3.2.2, which only prefers Default Case
  Folding. Behavior and tests are unchanged.

- 2026-12-22: Case-exact strings are ordered by code point by default. The
  Unicode Collation Algorithm, the only order before, becomes a host setting.
  Accepted by Dominic Kalkbrenner.
- 2026-12-23: The confirmation names the CI run of the text order checks on SQL
  Server; no check is pending.

### Implementation References

- [tests/Doka.Scim.Tests/Collation/ScimStringComparisonTests.cs](../../tests/Doka.Scim.Tests/Collation/ScimStringComparisonTests.cs)
- [tests/Doka.Scim.Tests/Precis/ScimUserNamePreparationTests.cs](../../tests/Doka.Scim.Tests/Precis/ScimUserNamePreparationTests.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.UserName.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.UserName.cs)

### Sources

- [RFC 8265, Preparation, Enforcement, and Comparison of Internationalized Strings Representing Usernames and Passwords](https://www.rfc-editor.org/rfc/rfc8265.html) (primary source; retrieved 2026-12-15). UsernameCaseMapped profile.
- [RFC 7613, Preparation, Enforcement, and Comparison of Internationalized Strings Representing Usernames and Passwords](https://www.rfc-editor.org/rfc/rfc7613.txt) (primary source; retrieved 2026-12-21). Userparts in section 3.1, case mapping in section 3.2.2.
- [The Unicode Standard, Version 18.0.0, Chapter 3, Conformance](https://www.unicode.org/versions/latest/core-spec/chapter-3/) (primary source; retrieved 2026-12-15). D145 canonical caseless matching.
- [UTS #10, Unicode Collation Algorithm](https://www.unicode.org/reports/tr10/) (primary source; retrieved 2026-12-15). DUCET and the identical level.
- [RFC 7644, section 3.4.2.3, Sorting](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.4.2.3) (primary source; retrieved 2026-12-22). Case-insensitive and case-sensitive Unicode alphabetic sort order.
- [RFC 4517, section 4.2.5, caseExactOrderingMatch](https://www.rfc-editor.org/rfc/rfc4517.html#section-4.2.5) (primary source; retrieved 2026-12-22). Code point collation of case-exact LDAP strings.
- [RFC 7644, section 3.4.2.2, Filtering](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.4.2.2) (primary source; retrieved 2026-10-24). `co`, `sw`, `ew` and ordering of strings.
