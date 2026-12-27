---
id: D-051
status: implemented
date: 2026-12-26
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Which engineering standards govern the implementation of the repository, who maintains them and which version is authoritative"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-051 -- Apply the current Doka engineering standards

## Context and Problem Statement

The implementation follows a catalog of engineering standards for .NET and C#
projects of the Doka project family. The project first adopted a fixed snapshot
of that catalog. The catalog has since been
extended, and the work in this repository is reviewed against its current
version. The catalog itself requires that a project adopting it names the
responsible maintainer and the authoritative version, and that
project-specific deviations are documented. It is maintained outside this
repository, so this record has to be understandable without it.

Which standards govern the implementation, and which version applies?

## Decision Drivers

- One authoritative set of rules for code, tests, documentation and
  decisions, applied the same way in every change.
- Improvements to the standards reach the repository without a separate
  adoption step per revision.
- Readers of the repository understand what the standards require without
  access to the catalog.
- Deviations are visible.

## Considered Options

- Apply the current maintained version, summarized here, with
  deviations recorded as ADRs
- Apply only a fixed snapshot
- Record no standards decision in the repository

## Decision Outcome

Chosen option: "Apply the current maintained version, summarized here, with
deviations recorded as ADRs", because the repository is reviewed against the
current rules. A public repository needs a self-contained statement of what they
require.

The provisions of this decision are:

- The Doka engineering standards apply to the implementation, its
  architecture, code, APIs, tests, samples and documentation. They do not
  select product functions; the specification and the RFCs define the
  product contract, and where they conflict, the RFCs come first.
- The owner of this repository maintains the standards outside it. The
  authoritative version is the current published version; a revision applies to
  every change made after it is published.
- Their binding areas are, in summary:
  - Principles: clear responsibilities, vertical slices, maintainability and
    resource use, sources for technical claims.
  - C# and code: nullable reference types, analyzers as errors, pattern matching
    and switch expressions with complete cases, and functional and data-oriented
    style. The area covers fluent materialization without spreads, spans where
    they pay off, and extension blocks. It also covers culture-independent
    comparisons, error handling and disposal, and no primary constructors except
    on records.
  - Runtime: async and cancellation passed to the actual work, timeouts as
    their own error, bounded concurrency.
  - Infrastructure: dependency approval, EF Core projections, no lazy
    loading, keyset paging where pages are large, structured logging without
    sensitive data, threat modeling for security-relevant changes.
  - Quality: tests in Arrange, Act, Assert form with separate success and
    rejection cases and no wall-clock limits. Cleanup and inspection without
    findings, formatting and file layout rules. Documentation of the public API
    and comments that explain why.
  - Documentation: README and guides, and decisions recorded as ADRs in
    MADR 4.0.0 with the Doka profile ([D-001](D-001-record-decisions-with-madr-4.0.0.md)).
- A project-specific deviation from a standard is recorded as an ADR or, for a
  local reason, as a WHY comment at the code.

### Consequences

- Good, because every change is checked against one current set of rules.
- Good, because the repository states what the rules require without the
  external catalog.
- Bad, because a revision of the standards can require follow-up changes in
  code that was correct under the previous version.
- Bad, because the summary here has to be kept in step when the catalog adds
  a new binding area.

### Confirmation

- Every change is verified with the repository's cleanup and inspection profiles
  and the file layout check. It must leave no findings, as the quality part of
  the standards requires. The [contributing
  guide](../../CONTRIBUTING.md#clean-up-and-inspect-the-code) lists the commands.
- Every change to the ADR corpus in this folder is checked against the Doka
  MADR profile before it is committed.

## Pros and Cons of the Options

### Apply the current maintained version, summarized here, with deviations recorded as ADRs

- Good, because the rules in force are the rules applied.
- Bad, because the summary has to follow every published revision.

### Apply only a fixed snapshot

- Good, because the rules would never change underneath the code.
- Bad, because later improvements, which the repository already follows,
  would have no basis, and reviews would apply two different versions.

### Record no standards decision in the repository

- Good, because nothing would need to be maintained here.
- Bad, because readers of a public repository could not tell which rules the
  code follows.

## More Information

The catalog records its own history and the reasons for each extension in its
origin notes, outside this repository. The binding areas above are a summary of
that catalog. The date of this record is no claim that the summary was compared
with the current version of the catalog.

### Re-evaluation Triggers

- The standards add or remove a binding area.
- Maintenance of the standards passes to someone else.
- A second team contributes to the repository and needs a pinned version.

### Decision History

- 2026-12-16: Decision recorded with status accepted.
- 2026-12-16: Dominic Kalkbrenner accepted the current maintained version as
  authoritative, replacing the earlier adoption of the 2026-10-28 snapshot in
  the project specification.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-18: Wording of the options and the outcome made project-centered;
  the decision is unchanged.
- 2026-12-24: The provisions name the maintainer of the standards. The context
  and the rejected option no longer name the date of the earlier snapshot.
- 2026-12-26: The record says that the binding areas summarize the catalog. The
  confirmation points to the commands of the contributing guide.

### Implementation References

- [.editorconfig](../../.editorconfig)
- [Doka.Scim.sln.DotSettings](../../Doka.Scim.sln.DotSettings)
- [Directory.Build.props](../../Directory.Build.props)
- [eng/file-layout](../../eng/file-layout)

### Sources

- No external sources; repository evidence only.
