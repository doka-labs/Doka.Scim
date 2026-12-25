---
id: D-001
status: implemented
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Format and location of the architecture decision records of Doka.Scim"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-001 -- Record decisions with MADR 4.0.0

## Context and Problem Statement

Doka.Scim already embodies many design decisions. They cover where resources are
persisted, how concurrent work is admitted and how client-specific conventions
are enabled. They also cover how Bulk requests are executed and how RFC
conformance is tracked. The reasons are spread over the guides in `docs/` and
over `// WHY:` comments in the code. A reader has no single place to look up why
the design looks the way it does. The same holds for rejected alternatives and
for the time to revisit a decision. Where and in which format should these
decisions be recorded?

## Decision Drivers

- A reader of the repository understands each decision without access to any
  other workspace.
- Each record states the alternatives, the consequences and the conditions
  under which the decision is reconsidered.
- Status, date and relationships of a record are machine-readable and are kept
  in one place only.
- The guides stay the authoritative description of behavior; the records
  explain the choice and link to them instead of repeating them.

## Considered Options

- MADR 4.0.0 records with the Doka profile in `docs/decisions/`
- Rationale sections inside the guides
- Free-form decision notes without a fixed structure

## Decision Outcome

Chosen option: "MADR 4.0.0 records with the Doka profile in `docs/decisions/`",
because it has two advantages. It gives every decision a fixed structure with
options, consequences and re-evaluation triggers. It also keeps the metadata in
one frontmatter block per record.

### Consequences

- Good, because every decision question has exactly one record with a stable
  ID that code comments and guides can name.
- Good, because the frontmatter is the only source of status, date and
  relationships, so no hand-maintained index can drift from the records.
- Neutral, because older history entries name the project specification. That
  planning document came before the records and is not published. The records
  stand on their own.
- Bad, because a change of behavior that touches a recorded decision now has
  to update the guide and the record together.

### Confirmation

- Each record in this folder starts with the thirteen metadata keys of
  [MADR-PROFILE.md](MADR-PROFILE.md) in the prescribed order and contains every
  required section once, in order. The CI job `decision-records` checks every
  record against the profile.
- Each record uses ASCII, LF line endings and a final newline.

## Pros and Cons of the Options

### MADR 4.0.0 records with the Doka profile in `docs/decisions/`

- Good, because the structure forces real alternatives and consequences.
- Good, because the format is shared with the other Doka repositories.
- Bad, because the profile adds required sections that cost effort for small
  decisions.

### Rationale sections inside the guides

- Good, because the reason stands next to the behavior it explains.
- Bad, because guides describe how to use the provider; rejected alternatives
  and re-evaluation triggers would make them harder to follow.
- Bad, because status and history of a decision would have no defined place.

### Free-form decision notes without a fixed structure

- Good, because writing a note costs little.
- Bad, because notes without required sections tend to omit the alternatives
  and the conditions for a new evaluation.

## More Information

The profile is described in [MADR-PROFILE.md](MADR-PROFILE.md); new records
start from [adr-template.md](adr-template.md). The [README](README.md) of this
folder introduces the corpus and lists no records.

### Re-evaluation Triggers

- MADR publishes a new major version.
- The Doka profile changes its required metadata or sections.

### Decision History

- 2026-12-10: Decision recorded with status proposed.
- 2026-12-11: Status changed from proposed to accepted.
- 2026-12-11: Acceptance given by Dominic Kalkbrenner in the review of the repository standards.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-24: The confirmation names the CI job that checks the records. The
  consequences explain the project specification in older history entries.

### Implementation References

- [MADR-PROFILE.md](MADR-PROFILE.md)
- [adr-template.md](adr-template.md)
- [README.md](README.md)

### Sources

- [MADR 4.0.0 full template](https://github.com/adr/madr/blob/4.0.0/template/adr-template.md) (primary source; retrieved 2026-12-10)
