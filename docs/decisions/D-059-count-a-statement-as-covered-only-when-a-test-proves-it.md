---
id: D-059
status: implemented
date: 2026-12-25
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "When the conformance catalog counts an applicable RFC statement as covered"
supersedes: []
superseded-by: []
amends: ["D-007"]
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-059 -- Count a statement as covered only when a test proves it

## Context and Problem Statement

[D-007](D-007-track-rfc-conformance-in-a-statement-catalog.md) counts a
statement as open only while no test is named for it. A review of all
catalogs on 2026-12-19 compared each statement with the RFC text, its tests
and the code. It found statements that contradict the code, paraphrases that
drop requirements, and statements that cite hundreds of unrelated tests. The
summary still reported zero open statements. RFC 8935 and RFC 8936 had no
catalog at all, although the provider implemented them. When does the catalog
count an applicable statement as covered?

## Decision Drivers

- A covered statement is proven by behavior, not by a named test.
- The statement text says what the RFC lines say.
- A reader can find the proving tests without unrelated entries.
- Every binding RFC the provider implements has a catalog.

## Considered Options

- Covered after a recorded proof review
- Covered as soon as a test is named

## Decision Outcome

Chosen option: "Covered after a recorded proof review", because named tests
showed coverage that the review then disproved.

The provisions of this decision are:

- A statement names only tests that prove it. A test proves a statement when
  it exercises the required behavior and asserts the observable result. This
  includes the rejection where the statement has one.
- Where the behavior is a guard, removing the guard makes a named test fail.
- Each applicable statement records the date of its last proof review and
  the verdict proven or not proven. A statement without a proven verdict
  counts as open.
- Each review records a digest of what was judged. The digest covers the
  digest of the RFC document, the lines, strength, role, text and note of the
  statement, and each named test. A test counts with its attributes, its
  signature, its body and the member that supplies its `MemberData`.
- The conformance tests compute the digest from the sources and fail when it
  differs. The failure names the statement and the new digest. The reviewer
  reads the statement, its RFC lines and its tests again, and then records the
  date and the new digest. No command writes the digests.
- The digest reads the tests as C# tokens. Spaces, line breaks, comments and
  trailing commas do not change it.
- The digest does not cover helpers and fixtures outside the test, nor the
  product code. A lost behavior of the product code shows in the named tests,
  which then fail.
- The catalog holds no run data. The CI jobs publish the commit, the versions
  and the result of the last run in their summary and with their results.
- The statement text keeps every requirement of its RFC lines. A review that
  finds a dropped or added requirement corrects the text.
- The summary reports proven and open statements per RFC.

### Consequences

- Good, because the summary reports conformance that a review confirmed.
- Good, because each statement points to the tests that matter.
- Good, because a changed statement or test cannot keep an old verdict
  unnoticed.
- Bad, because every catalog needs a full proof review, and a changed test
  can require a new review of the statements it proves.
- Bad, because the catalog grows by a review date, a verdict and a digest per
  statement.
- Bad, because a change of a test helper can weaken a proof and leave the digest
  as it was.

### Confirmation

Checks performed by the conformance tests on 2026-12-24:

- `ConformanceCatalogTests.Load_CommittedCatalog_CoversTheBindingStandards` loads all 14
  catalogs, including RFC 8935 and RFC 8936.
- `ConformanceCatalogTests.Reviews_ApplicableStatements_CarryVerdictAndDate`
  finds a valid review date and verdict on every applicable statement.
- `ConformanceCatalogTests.Reviews_ApplicableStatements_AreProven` fails while an
  applicable statement lacks the verdict proven.
- `ConformanceCatalogTests.Reviews_ApplicableStatements_JudgedTheCurrentContent`
  fails while a recorded digest differs from the current statement or its tests.
- `ConformanceReviewDigestTests` proves which changes alter the digest: a
  changed assertion, case, `MemberData` member or note does, and a changed layout
  or comment does not.
- The `Problems_` cases of `ConformanceCatalogTests` name a statement without
  a review or with an invalid date or verdict.
- They also name a review on a statement that does not apply. The
  `Unproven_` case names each statement without a proven verdict.
- `ConformanceCatalogTests.Render_CommittedView_MatchesTheCatalog` compares the
  summary of proven and open statements per RFC with the catalog.
- The summary reports zero open statements in all 14 catalogs.

A second, independent review on 2026-12-24 read 145 randomly drawn statements
from all 14 catalogs, 117 applicable and 28 not applicable. It found 130 of them
proven, 7 with an incomplete proof and 8 with a wrong catalog text. It found no
behavior against an RFC. For 80 applicable statements it relied on the tests
without reading the production code. The 15 findings are corrected.

## Pros and Cons of the Options

### Covered after a recorded proof review

- Good, because coverage means proven behavior.
- Good, because the catalog shows when each statement was last checked.
- Bad, because the review effort recurs with test changes.

### Covered as soon as a test is named

- Good, because the conformance tests can check it mechanically.
- Bad, because a named test that does not prove the statement still counts
  as coverage.

## More Information

The digest needs no compiler library. The conformance project reads the sources
with a small tokenizer. The .NET SDK gives a test project no C# parser, and a
library for it would be a new dependency.

The review of 2026-12-19 is the starting point: its verdicts per statement
seed the first recorded reviews after the corrections. D-007 keeps its
catalog structure; this record replaces its rule for open statements.

### Re-evaluation Triggers

- A binding RFC is added, updated or obsoleted.
- The proof review can be checked mechanically for a class of statements.

### Decision History

- 2026-12-20: Decision recorded with status proposed.
- 2026-12-20: Status changed from proposed to accepted.
- 2026-12-20: Acceptance given by Dominic Kalkbrenner after review of the draft,
  with a review date and a verdict per catalog statement.
- 2026-12-20: This record amends D-007, which keeps the catalog structure and
  takes over the measure of proven statements.
- 2026-12-21: Status changed from accepted to implemented.
- 2026-12-21: Every applicable statement of the 14 catalogs carries a recorded
  proof review. The confirmation names the conformance tests that enforce the
  verdict and the review date.
- 2026-12-21: Implementation confirmed by the checks under Confirmation in the
  test suites run on 2026-12-21.
- 2026-12-24: D-007 alone names the documents with a catalog.
- 2026-12-24: Each review records a digest of the statement and its tests, and
  the CI jobs publish the versions and the last run.
- 2026-12-24: The second, independent review of a sample took place.
- 2026-12-25: The context describes the missing catalogs in the past tense.

### Implementation References

- [tests/Doka.Scim.Conformance.Tests/ConformanceReviews.cs](../../tests/Doka.Scim.Conformance.Tests/ConformanceReviews.cs)
- [tests/Doka.Scim.Conformance.Tests/ConformanceCatalogTests.Reviews.cs](../../tests/Doka.Scim.Conformance.Tests/ConformanceCatalogTests.Reviews.cs)
- [tests/Doka.Scim.Conformance.Tests/ConformanceReviewDigest.cs](../../tests/Doka.Scim.Conformance.Tests/ConformanceReviewDigest.cs)
- [tests/Doka.Scim.Conformance.Tests/TestSources.cs](../../tests/Doka.Scim.Conformance.Tests/TestSources.cs)
- [.github/actions/run-tests/action.yml](../../.github/actions/run-tests/action.yml)
- [.github/workflows/conformance.yml](../../.github/workflows/conformance.yml)
- [conformance/rfc8935.json](../../conformance/rfc8935.json)
- [conformance/rfc8936.json](../../conformance/rfc8936.json)
- [docs/conformance/README.md](../conformance/README.md)

### Sources

- [RFC 8935](https://www.rfc-editor.org/rfc/rfc8935) (primary source; retrieved 2026-12-19). Push delivery of security event tokens.
- [RFC 8936](https://www.rfc-editor.org/rfc/rfc8936) (primary source; retrieved 2026-12-19). Poll delivery of security event tokens.
