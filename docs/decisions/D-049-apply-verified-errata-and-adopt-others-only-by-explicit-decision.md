---
id: D-049
status: implemented
date: 2026-12-27
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "How errata of the binding RFCs and editorial observations on them affect the provider's behavior"
supersedes: []
superseded-by: []
amends: []
amended-by: ["D-058"]
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-049 -- Apply verified errata and adopt others only by explicit decision

## Context and Problem Statement

The RFC Editor lists errata for the binding RFCs with a status: Verified,
Held for Document Update, Reported or Rejected. Only verified errata are
confirmed corrections; held and reported errata are proposals, and some of
them contradict each other or the published text. The specification of the
project also records editorial observations on examples and definitions that
change no requirement. On 2026-12-16 RFC 7642, 7643, 7644 and 9865 had 67
errata in total, four of them reported since 2026-10-25; RFC 8935, 8936, 9944
and 9967 had none.

How do errata and editorial observations affect what the provider does?

## Decision Drivers

- The provider's behavior follows the normative text as corrected by the
  Internet standards process.
- A proposal that is not verified changes behavior only where it resolves a
  contradiction inside the published text, and a record names both
  passages.
- New errata are noticed and evaluated, not discovered by accident.

## Considered Options

- Apply verified errata; adopt held or reported errata only to resolve a
  named contradiction; ignore rejected errata
- Apply every erratum that is not rejected

## Decision Outcome

Chosen option: "Apply verified errata; adopt held or reported errata only
to resolve a named contradiction; ignore rejected errata", because verified
errata belong to the standard. Unverified proposals can be wrong or
conflict, so they settle only what the published text leaves contradictory.

The provisions of this decision are:

- Verified errata are applied as part of the RFC text; the conformance view
  states their effect where a statement depends on them.
- A held or reported erratum changes behavior only where it resolves a
  contradiction inside the published text. The record that adopts it names
  both contradicting passages, the erratum and the tests that prove the
  chosen side. Without such a contradiction the published text applies, even
  where an erratum would simplify the code.
- Rejected errata are not applied.
- Editorial observations on examples, definitions or registry text that
  change no requirement, such as example syntax in RFC 9865 and RFC 9967,
  change no behavior.
- The errata of each binding RFC are compared with the RFC Editor at each
  review. A changed status or a new erratum triggers the re-evaluation of the
  ADRs that name it, or a new decision when it affects behavior.

### Consequences

- Good, because the behavior is traceable to the corrected standard or to a
  named contradiction of its text.
- Good, because new errata reach a decision instead of drifting into code.
- Bad, because each review needs a comparison with the RFC Editor.
- Bad, because where the provider adopts an unverified erratum, a later
  decision of the RFC Editor can require a change.

### Confirmation

- Performed 2026-12-16: the errata pages of the RFC Editor were compared with
  the earlier snapshot of 2026-10-25. The comparison covered RFC 7642, 7643,
  7644, 9865, 9944, 9967, 8935 and 8936. The 63 known errata kept their status.
  New and reported since then: RFC 7643 errata 9292 and 9293 (`caseExact: true`
  for `Group.members.value` and `User.groups.value`) and RFC 7644 errata 9309
  and 9310 (quoting of filter values in two examples).
- Performed 2026-12-27, before the first release candidate: the errata of the
  same eight RFCs were compared again. The RFC Editor lists 67, the 63 known ones
  and the four reported since. None was added or changed after 2026-12-16.
- Errata 9309 and 9310 change no behavior: the filter parser already follows
  the ABNF, which requires JSON values. `ScimFilterParserTests` rejects the
  unquoted value of erratum 9309 and the single-quoted value of erratum 9310;
  a parser mutation accepting both makes the test fail.
- Errata 9292 and 9293 are adopted by
  [D-050](D-050-compare-member-and-group-identifiers-case-exactly.md).

## Pros and Cons of the Options

### Apply verified errata; adopt held or reported errata only to resolve a named contradiction; ignore rejected errata

- Good, because the provider deviates from the published text only where
  that text contradicts itself.
- Bad, because a good proposal without such a contradiction does not take
  effect until it is verified.

### Apply every erratum that is not rejected

- Good, because likely corrections would be applied early.
- Bad, because held and reported errata can be wrong or contradict each other,
  and behavior would change without a decision.

## More Information

[D-058](D-058-never-let-a-record-replace-a-specification-duty.md) amends this
record: a decision alone no longer adopts a held or reported erratum.
[D-022](D-022-resolve-conflicting-characteristics-of-the-core-schemas.md),
[D-044](D-044-read-ambiguous-rfc-7644-rules-for-filters-patch-preconditions-and-bulk.md)
and [D-050](D-050-compare-member-and-group-identifiers-case-exactly.md) adopt
errata at contradictions they name.

The conformance catalog is recorded in
[D-007](D-007-track-rfc-conformance-in-a-statement-catalog.md) and published in
[docs/conformance](../conformance/README.md).

### Re-evaluation Triggers

- The RFC Editor changes the status of an erratum named in an ADR.
- A new erratum to a binding RFC is reported.
- A binding RFC is obsoleted or updated.

### Decision History

- 2026-12-16: Decision recorded with status accepted.
- 2026-12-16: It records the handling of errata that the project specification
  applied with the owner's acceptance. It also records the comparison with the
  RFC Editor performed on this date.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-20: Amended by D-058. A held or reported erratum now changes behavior
  only where it resolves a named contradiction of the published text. Adopting
  one by decision alone is no longer allowed.
- 2026-12-20: Pending: D-029 and D-031 are re-evaluated against this rule.
- 2026-12-21: D-029 and D-031 are re-evaluated against the amended rule; neither
  rests on a held or reported erratum any longer.
- 2026-12-24: The rule for errata stands only here; D-058 refers to it. The
  provision is unchanged.
- 2026-12-27: The errata were compared again before the first release candidate.
  Nothing changed.

### Implementation References

- [conformance](../../conformance)
- [tests/Doka.Scim.Protocol.Tests/Filters/ScimFilterParserTests.cs](../../tests/Doka.Scim.Protocol.Tests/Filters/ScimFilterParserTests.cs)
- [docs/conformance/README.md](../conformance/README.md)

### Sources

- [RFC Editor, all errata as JSON](https://www.rfc-editor.org/errata.json) (primary source; retrieved 2026-12-27). Status and dates of the errata of all eight RFCs.
- [RFC Errata for RFC 7643](https://www.rfc-editor.org/errata/rfc7643) (primary source; retrieved 2026-12-16). Status of all errata including 9292 and 9293.
- [RFC Errata for RFC 7644](https://www.rfc-editor.org/errata/rfc7644) (primary source; retrieved 2026-12-16). Status of all errata including 9309 and 9310.
- [RFC Errata for RFC 7642](https://www.rfc-editor.org/errata/rfc7642) (primary source; retrieved 2026-12-16)
- [RFC Errata for RFC 9865](https://www.rfc-editor.org/errata/rfc9865) (primary source; retrieved 2026-12-16)
- [RFC Errata for RFC 9967](https://www.rfc-editor.org/errata/rfc9967) (primary source; retrieved 2026-12-16). No errata.
- [RFC Errata for RFC 9944](https://www.rfc-editor.org/errata/rfc9944) (primary source; retrieved 2026-12-16). No errata.
- [RFC Errata for RFC 8935](https://www.rfc-editor.org/errata/rfc8935) (primary source; retrieved 2026-12-16). No errata.
- [RFC Errata for RFC 8936](https://www.rfc-editor.org/errata/rfc8936) (primary source; retrieved 2026-12-16). No errata.
