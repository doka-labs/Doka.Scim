---
id: D-058
status: implemented
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Which statements of the binding RFCs a decision record may settle, and how errata enter the behavior"
supersedes: []
superseded-by: []
amends: ["D-049"]
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-058 -- Never let a record replace a specification duty

## Context and Problem Statement

The project aims at full conformance with RFC 7642, 7643, 7644, 9865, 9944,
9967, 8935 and 8936. An earlier rule let a record waive any SHOULD by
naming a reason.
[D-049](D-049-apply-verified-errata-and-adopt-others-only-by-explicit-decision.md)
let a record adopt a held or reported erratum in place of the published
text. Several records then settled required behavior without implementing or
proving it, and the conformance view still looked complete. Which RFC
statements may a record settle, and how do errata enter the behavior?

## Decision Drivers

- Every MUST, SHALL and SHOULD of a binding RFC is implemented and proven.
- A record never stands in for an implementation or a proof.
- Real ambiguity in the RFCs gets one visible, tested answer.
- Clients that deviate from the RFCs can be served without changing the
  default.

## Considered Options

- Prove every duty, records only for four cases
- Follow every SHOULD unless a record names a reason for the deviation

## Decision Outcome

Chosen option: "Prove every duty, records only for four cases", because a
waiver by record let required behavior stay unbuilt and unproven.

The provisions of this decision are:

- Every MUST, MUST NOT, SHALL, SHALL NOT, SHOULD, SHOULD NOT, REQUIRED and
  RECOMMENDED that applies to the provider is implemented and proven by
  tests.
- A record about such a statement is allowed only in these cases:
  - The RFC contradicts itself, and the record names both passages and the
    chosen side.
  - Two binding RFCs contradict each other. The SCIM-specific rule is the
    default, the host may choose the other rule by an explicit option, and
    the record names both passages, the default and the option.
  - The RFC leaves an explicit choice, such as MAY or behavior it calls
    implementation-specific or out of scope.
  - The statement addresses another role, such as a client, IANA or a
    network operator.
  - The record defines a compatibility for a named client that deviates from
    the RFC. It applies only by explicit opt-in per connection, and every
    other connection keeps the RFC behavior.
- In every case tests prove the chosen behavior.
- Verified errata apply as part of the RFC text. A held or reported erratum
  changes behavior only where it resolves a contradiction of the published
  text that a record names. Rejected errata do not apply.
- Records that rely on an erratum without such a contradiction lose that
  basis and are re-evaluated. This concerns at least
  [D-029](D-029-check-new-passwords-against-length-and-an-offline-blocklist.md)
  and [D-031](D-031-compare-strings-by-unicode-rules-and-user-names-by-precis.md).
- The provider does not accept anonymous resource requests. This uses the
  choice RFC 7644 section 2.2 leaves and stays proven by tests.
- Every unauthenticated resource request receives HTTP 401, including POST to
  `/Users` and `/Bulk`. No anonymously created user exists, so the
  confirmation of RFC 7644 section 7.6 does not apply.
- Anonymous self-registration can be built by an authenticated host
  component that relays the request after its own checks.

### Consequences

- Good, because no required behavior can stay unbuilt behind a record.
- Good, because each remaining record about an RFC statement names its case
  and its tests.
- Good, because a contradiction between SCIM and a general RFC it builds on
  gets the SCIM answer by default without taking the other answer from a
  host that needs it.
- Bad, because records that waived duties are replaced by implementation
  work, see the review of the records.
- Bad, because a reported erratum that would simplify the code applies only
  when it resolves a named contradiction.

### Confirmation

Checks performed by the test suites:

- `ConformanceCatalogTests.ApplicableStatements_AreProven` shows that every
  applicable MUST, SHALL and SHOULD in the catalog has a proving test, as
  [D-059](D-059-count-a-statement-as-covered-only-when-a-test-proves-it.md)
  defines.
- `PostCreation_AnonymousCaller_Returns401WithScimErrorAndCreatesNoUser`
  rejects an anonymous creation.
  `GetUsers_AnonymousCallerOfHostThatCanChallenge_Returns401WithScimError`
  rejects an anonymous read.
- `ScimPutValidatorTests` shows the SCIM default and the host option of the
  case of two contradicting RFCs that
  [D-037](D-037-confirm-proven-repeats-of-conditional-writes.md) records.
- [D-023](D-023-validate-references-lists-and-language-values-by-their-own-rules.md)
  and
  [D-027](D-027-limit-client-conventions-to-named-profiles-and-agreements.md)
  name each deviation of the profiles that
  [D-004](D-004-select-client-conventions-per-connection.md) lets a
  channel select. Their tests show that other channels keep the RFC behavior.
- The tests of [D-053](D-053-map-undefined-client-members-through-named-agreements.md)
  show that a client without the agreement keeps the RFC behavior on PUT and
  for `noTarget`.

## Pros and Cons of the Options

### Prove every duty, records only for four cases

- Good, because conformance is measured by behavior and tests.
- Good, because client compatibility stays possible without weakening the
  default.
- Bad, because every former waiver turns into implementation work.

### Follow every SHOULD unless a record names a reason for the deviation

- Good, because a costly SHOULD can be set aside quickly.
- Bad, because a record replaces the implementation, and the deviation looks
  like a decision instead of a gap.

## More Information

The same rule stands in the engineering standards of the project since
2026-12-19. It amends D-049, which keeps the comparison with the RFC
Editor and the handling of editorial observations.

### Re-evaluation Triggers

- A binding RFC is updated or obsoleted.
- An erratum of a binding RFC changes its status.
- A supported deployment needs anonymous resource requests in the provider.

### Decision History

- 2026-12-20: Decision recorded with status proposed.
- 2026-12-20: Status changed from proposed to accepted.
- 2026-12-20: Acceptance given by Dominic Kalkbrenner after review of the draft,
  including the re-evaluation of D-029 and D-031.
- 2026-12-20: This record amends D-049. D-049 keeps the errata comparison and
  applies held or reported errata only to named contradictions.
- 2026-12-21: The refusal of anonymous resource requests and its tests move here
  from a record removed before publication; this record replaces no other
  record.
- 2026-12-21: The confirmation names the performed checks. D-029 and D-031 are
  re-evaluated. The PUT and noTarget test of D-053 stays pending.
- 2026-12-21: The PUT and `noTarget` test of D-053 exists; no check is
  pending.
- 2026-12-21: Status changed from accepted to implemented.
- 2026-12-22: Dominic Kalkbrenner added the case of two binding RFCs that
  contradict each other: the SCIM-specific rule is the default and the other
  rule an explicit host option. D-037 applies it to validators after a
  transformed PUT.
- 2026-12-24: The confirmation names D-023 and D-027 as the records of the
  client deviations, because D-004 keeps only the selection of a profile.

### Implementation References

- [docs/conformance/README.md](../conformance/README.md)
- [tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimHostAuthenticationTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimHostAuthenticationTests.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimMemberAgreementTests.Standard.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimMemberAgreementTests.Standard.cs)

### Sources

- [RFC 7644 section 2](https://www.rfc-editor.org/rfc/rfc7644#section-2) (primary source; retrieved 2026-12-19). Anonymous requests and the authorization model.
- [RFC 7644, section 7.6, Anonymous Requests](https://www.rfc-editor.org/rfc/rfc7644.html#section-7.6) (primary source; retrieved 2026-10-24). Measures for anonymous requests and the confirmation of anonymously created users.
- [RFC 2119, Key words for use in RFCs to Indicate Requirement Levels](https://www.rfc-editor.org/rfc/rfc2119.html) (primary source; retrieved 2026-12-16). Meaning of SHOULD and MAY.
