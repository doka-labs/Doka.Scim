---
id: D-029
status: implemented
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Responsibility for and content of the policy that admits a password assigned through SCIM"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-029 -- Check new passwords against length and an offline blocklist

## Context and Problem Statement

RFC 7643 defines `User.password` as a write-only string and RFC 7644 asks for
its preparation under the PRECIS OpaqueString profile. Neither defines which
passwords a provider accepts. NIST SP 800-63B requires at least 15 characters
for single-factor passwords and a check against a blocklist of commonly used,
expected or compromised values. It allows no other composition rules or periodic
changes. The printed schema in RFC 7643 section 8.7.1 marks `password`
`caseExact: false`. That section calls the schema an example whose values MAY
change where permitted. Erratum 9190 (reported) proposes true.

Who decides which passwords are accepted, what does the provider check when
the host decides nothing, and which case characteristic does `password` have?

## Decision Drivers

- The host owns its password policy; the provider applies it at the one place
  where SCIM assigns passwords.
- A host without a policy still gets a safe baseline.
- The baseline follows current guidance: length and known values, no
  character class rules.
- The check runs without network access and does not leak the password.
- Passwords keep their case.

## Considered Options

- Host policy with a replaceable offline baseline of length, blocklist and
  context values
- No provider policy; accept every prepared password
- A composition policy with character classes and a strength score

## Decision Outcome

Chosen option: "Host policy with a replaceable offline baseline of length,
blocklist and context values", because a host without its own policy gets the
checks current guidance recommends. A host with its own policy replaces or
extends the baseline through the same validator.

The provisions of this decision are:

- `password` is `caseExact: true` in the published schema, using the choice
  of RFC 7643 section 8.7.1; it stays `writeOnly`, `returned: never` and
  `uniqueness: none`. The comparison form is
  the OpaqueString preparation with NFC and without case mapping.
- The host decides the acceptance policy through
  `IScimPasswordAssignmentPolicy`, which a central validator applies on every
  assignment and change. Without a host policy the shipped
  `ScimOfflinePasswordPolicy` applies; a host can replace or extend it.
- The baseline accepts 15 to 1024 Unicode code points after full preparation
  including NFC, with no reduction for multi-factor authentication.
- The baseline rejects a password that, as a whole, matches an entry of the
  shipped versioned offline blocklist under Unicode canonical caseless
  matching (D145).
- It also rejects whole-value matches of context values. The User's `userName`
  is always compared and needs no release by the host. Assigned `emails.value`
  entries and host service names are compared when the host releases them
  through `IScimPasswordContextGrant`. For each context value C it also rejects
  C followed by D, by S, or by D and S. D is one to four ASCII digits. S is
  exactly one of the 32 printable ASCII special characters.
- The baseline adds no character class requirement and no strength score.
- The blocklist is derived from the Probable-Wordlists corpus as redistributed
  in a pinned snapshot of gchan/password_blocklist. The data is licensed under
  CC BY-SA 4.0. Its attribution and license ship in the package as
  `licenses/Password-blocklist.txt`. They are named in the package license
  expression.

### Consequences

- Good, because every SCIM password assignment passes one validator, whatever
  the endpoint or integration.
- Good, because the baseline needs no network and no extra package at
  runtime.
- Good, because a password made of the user's own login or email, possibly
  with a short suffix, is refused.
- Bad, because the embedded blocklist adds about 20 MB of decoded data. The
  first password assignment loads it and waits for it; a host that never
  receives a password does not load it.
- Bad, because the blocklist data is CC BY-SA 4.0, which binds anyone who
  redistributes the data to attribution and share-alike; the code stays under
  AGPL-3.0-only.
- Bad, because the shipped list ages; a host that needs current breach data
  has to add its own policy.

### Confirmation

Checks already performed by the test suites:

- `ScimPasswordPreparationTests` accepts and rejects the length vectors after
  preparation.
- `ScimPasswordBlocklistTests` rejects a whole caseless corpus value and accepts
  a corpus value inside a longer passphrase. It rejects a folded or canonically
  equivalent context value with a whole-value suffix. It accepts a context value
  with another suffix or followed by other text. It refuses use before the list
  is loaded or after a failed load.
- `ScimCredentialTests` rejects a short password under the baseline without a
  derivation. It derives a verifier for the same password under a replaced
  policy. It rejects an authorized context value and ignores an unauthorized
  one.
- `ScimCredentialPolicyTests` rejects a password equal to the `userName` without
  a context grant.
- `SchemaDiscoveryTests.Representations` publishes `password` with its
  characteristics.

## Pros and Cons of the Options

### Host policy with a replaceable offline baseline of length, blocklist and context values

- Good, because it follows the length and blocklist recommendations without
  composition rules.
- Good, because hosts keep full control through the same contract.
- Bad, because the package carries data under a share-alike license.

### No provider policy; accept every prepared password

- Good, because the package would carry no data and no policy.
- Bad, because a host that forgets to register a policy would accept any
  password, including `password` itself.

### A composition policy with character classes and a strength score

- Good, because it is a familiar form of password policy.
- Bad, because current guidance advises against composition rules, and a
  strength score adds a heuristic that rejects long passphrases arbitrarily.

## More Information

How verifiers are derived from accepted passwords is recorded in
[D-014](D-014-derive-argon2id-password-verifiers-with-bouncycastle.md). The
data notice is
[src/Doka.Scim/Credentials/Data/NOTICE.txt](../../src/Doka.Scim/Credentials/Data/NOTICE.txt);
the generator is described in
[eng/password-blocklist/README.md](../../eng/password-blocklist/README.md).

### Re-evaluation Triggers

- NIST revises its length or blocklist recommendations.
- Erratum 9190 is verified or rejected.
- A supported deployment cannot accept CC BY-SA 4.0 data in its package.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner as closed decisions of the project
  specification. The policy responsibility, baseline, lengths, blocklist,
  context values and derivations were accepted before implementation, and the
  blocklist data basis including its license on 2026-10-30.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-21: The caseExact choice for password rests on RFC 7643 section 8.7.1,
  which lets values of the printed schema change, as D-058 requires. Erratum
  9190 is no longer its basis; behavior and tests are unchanged.
- 2026-12-21: The project license changed from MIT to AGPL-3.0-only; the
  blocklist data keeps CC BY-SA 4.0.
- 2026-12-24: The baseline compares the `userName` without a release by the
  host, as this record already described. The list is loaded with the first
  password assignment instead of with the policy object.

### Implementation References

- [src/Doka.EntityFrameworkCore.Scim/Credentials/IScimPasswordAssignmentPolicy.cs](../../src/Doka.EntityFrameworkCore.Scim/Credentials/IScimPasswordAssignmentPolicy.cs)
- [src/Doka.EntityFrameworkCore.Scim/Credentials/ScimOfflinePasswordPolicy.cs](../../src/Doka.EntityFrameworkCore.Scim/Credentials/ScimOfflinePasswordPolicy.cs)
- [src/Doka.Scim/Credentials/ScimPasswordPreparation.cs](../../src/Doka.Scim/Credentials/ScimPasswordPreparation.cs)
- [src/Doka.Scim/Credentials/ScimPasswordBlocklist.cs](../../src/Doka.Scim/Credentials/ScimPasswordBlocklist.cs)
- [tests/Doka.EntityFrameworkCore.Scim.Tests/Credentials/ScimCredentialTests.cs](../../tests/Doka.EntityFrameworkCore.Scim.Tests/Credentials/ScimCredentialTests.cs)

### Sources

- [NIST Special Publication 800-63B, part of the SP 800-63-4 Digital Identity Guidelines](https://pages.nist.gov/800-63-4/sp800-63b.html) (primary source; retrieved 2026-12-15). Minimum of 15 characters for single-factor passwords, blocklist of commonly used, expected or compromised values, no other composition rules.
- [RFC 8265, Preparation, Enforcement, and Comparison of Internationalized Strings Representing Usernames and Passwords](https://www.rfc-editor.org/rfc/rfc8265.html) (primary source; retrieved 2026-12-15). OpaqueString profile.
- [RFC 7643, section 8.7.1, Resource Schema Representation](https://www.rfc-editor.org/rfc/rfc7643.html#section-8.7.1) (primary source; retrieved 2026-12-21). Values of the printed schema MAY change where permitted.
- [RFC Errata Report 9190](https://www.rfc-editor.org/errata/eid9190) (primary source; retrieved 2026-10-25). Reported correction of `password.caseExact`.
- [gchan/password_blocklist at e0ae45e](https://github.com/gchan/password_blocklist/tree/e0ae45e389036dbb7efd3c30b1cf7c52611220ce) (primary source; retrieved 2026-10-30). Pinned data snapshot and its CC BY-SA 4.0 attribution.
