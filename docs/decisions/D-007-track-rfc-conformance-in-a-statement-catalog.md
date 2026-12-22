---
id: D-007
status: implemented
date: 2026-12-21
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "How the repository records which RFC statements apply and which tests prove them"
supersedes: []
superseded-by: []
amends: []
amended-by: ["D-059"]
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-007 -- Track RFC conformance in a statement catalog

## Context and Problem Statement

Doka.Scim implements eight RFCs: RFC 7642, RFC 7643, RFC 7644, RFC 9865,
RFC 9944, RFC 9967, RFC 8935 and RFC 8936. A claim of conformance is only
useful if a reader can see three things for every section. These are the
statements that apply to this provider, why the others do not, and which
tests prove each applicable statement. How does the
repository record this so that the record cannot silently drift from the RFC
text and from the tests?

## Decision Drivers

- Every section of every RFC is accounted for, including sections that impose
  no obligation on the provider.
- Each statement that applies names the tests that prove it, and each named
  test exists in the built test assemblies.
- A statement counts as covered only when a test proves it, as defined by
  [D-059](D-059-count-a-statement-as-covered-only-when-a-test-proves-it.md).
- The record pins the exact RFC text it was made from.
- The human-readable view is derived from the data and cannot be edited out of
  step with it.

## Considered Options

- JSON statement catalog with a generated Markdown view
- Hand-written conformance pages
- Test names and attributes as the only record

## Decision Outcome

Chosen option: "JSON statement catalog with a generated Markdown view",
because the catalog in `conformance/` holds each statement with its line range,
strength, role, applicability and tests, the view in `docs/conformance/` is
generated from it, and the conformance tests check both.

The provisions of this decision are:

- Each binding RFC has one catalog file in `conformance/`, including
  RFC 8935 and RFC 8936.
- Each statement keeps every requirement of its RFC lines and names only the
  tests that prove it.
- A statement counts as covered only after a recorded proof review with the
  verdict proven, as
  [D-059](D-059-count-a-statement-as-covered-only-when-a-test-proves-it.md)
  defines. A named test alone does not make a statement covered.
- The view in `docs/conformance/` is generated from the catalog.

### Consequences

- Good, because each catalog file names the RFC text it was made from and its
  SHA-256 digest, so the line ranges refer to a fixed text.
- Good, because a statement that does not apply must give a reason and name no
  test, and a test named for a statement must exist in a built test assembly.
- Good, because the committed view is compared with the view rendered from the
  catalog; `DOKA_SCIM_WRITE_CONFORMANCE=1` regenerates it.
- Bad, because renaming or removing a test that the catalog names fails the
  conformance tests until the catalog is updated in the same change.
- Bad, because each statement needs a recorded proof review, and a changed
  test can require a new review of the statements it proves.

### Confirmation

Checks performed by the conformance tests on 2026-12-21:

- `ConformanceCatalogTests` checks that the catalog covers all 14 binding
  documents, including RFC 8935 and RFC 8936.
- The same class checks that statement IDs are unique and well formed, and
  that strengths, kinds and line ranges are known.
- It checks that statements that do not apply give a reason and name no
  test.
- It checks that every named test exists in the built test assemblies.
- `ConformanceCatalogTests.CommittedView_MatchesTheCatalog` compares the
  committed view with the view rendered from the catalog.
- `ConformanceCatalogTests.ApplicableStatements_AreProven` fails for an
  applicable statement without a proven verdict.
  `ApplicableStatements_CarryAProofReviewWithVerdictAndDate` fails for one
  without a valid review date.
- Every applicable statement carries a proven verdict, and the summary
  reports zero open statements.

The summary of 2026-12-17 counted named tests, not proofs. A review on
2026-12-19 found statements that contradict the code or whose tests do not
prove them. That earlier summary is no confirmation.

## Pros and Cons of the Options

### JSON statement catalog with a generated Markdown view

- Good, because structure and completeness can be checked by tests.
- Good, because readers get linked pages per RFC section without maintaining
  them by hand.
- Bad, because the catalog is a large data file that changes with test names.

### Hand-written conformance pages

- Good, because the pages could explain each statement in prose.
- Bad, because nothing would detect a missing section, a stale test name or a
  changed RFC text.

### Test names and attributes as the only record

- Good, because there would be no separate file to maintain.
- Bad, because sections without an obligation and statements that do not apply
  would have no place, so completeness could not be shown.

## More Information

The view starts at [docs/conformance/README.md](../conformance/README.md) with
one page per RFC. A statement counts as open while it applies to this provider
and has no proven verdict from a recorded proof review.
[D-059](D-059-count-a-statement-as-covered-only-when-a-test-proves-it.md)
amends this record with that rule.

### Re-evaluation Triggers

- The RFC Editor publishes an update or erratum that changes the text of a
  catalogued section.
- A further SCIM RFC is implemented.

### Decision History

- 2026-12-10: Decision recorded with status proposed.
- 2026-12-11: Status changed from proposed to accepted.
- 2026-12-11: Acceptance given by Dominic Kalkbrenner in the review of the repository standards.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-20: Amended by D-059. A statement counts as covered only when a
  recorded review finds that a test proves it; a named test is not enough.
- 2026-12-20: The scope grows to eight RFCs with catalogs for RFC 8935 and RFC
  8936. The summary of zero open statements no longer counts as confirmation.
- 2026-12-21: All 14 catalogs exist, including RFC 8935 and RFC 8936. Every
  applicable statement carries a proven review, and the conformance tests
  enforce it.

### Implementation References

- [conformance](../../conformance)
- [docs/conformance/README.md](../conformance/README.md)
- [tests/Doka.Scim.Conformance.Tests/ConformanceCatalog.cs](../../tests/Doka.Scim.Conformance.Tests/ConformanceCatalog.cs)
- [tests/Doka.Scim.Conformance.Tests/ConformanceView.cs](../../tests/Doka.Scim.Conformance.Tests/ConformanceView.cs)
- [tests/Doka.Scim.Conformance.Tests/ConformanceCatalogTests.cs](../../tests/Doka.Scim.Conformance.Tests/ConformanceCatalogTests.cs)
- [tests/Doka.Scim.Conformance.Tests/ConformanceCatalogTests.Reviews.cs](../../tests/Doka.Scim.Conformance.Tests/ConformanceCatalogTests.Reviews.cs)
- [tests/Doka.Scim.Conformance.Tests/ConformanceReviews.cs](../../tests/Doka.Scim.Conformance.Tests/ConformanceReviews.cs)

### Sources

- [RFC 7644, System for Cross-domain Identity Management: Protocol, plain text](https://www.rfc-editor.org/rfc/rfc7644.txt) (primary source; retrieved 2026-12-10). The retrieved text has the SHA-256 digest recorded in `conformance/rfc7644.json`.
