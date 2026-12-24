---
id: D-023
status: implemented
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Validation of reference values, primary flags, canonical values, email values and language and time zone values"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-023 -- Validate references, lists and language values by their own rules

## Context and Problem Statement

RFC 7643 leaves several value rules open or states them in tension:

- Section 2.3.7 requires a reference to be HTTP addressable and also allows
  identifiers such as URNs; section 7 lists both service endpoints and
  identifiers under `referenceTypes: uri`.
- Section 2.4 allows at most one `primary: true` per list but does not say what
  a provider does with a list that has two.
- Sections 2.3.1 and 7 call `canonicalValues` suggestions and let a provider
  restrict values or ignore unknown ones.
- Section 4.1.2 says email values SHOULD be canonicalized according to
  RFC 5321. Phone numbers SHOULD be canonicalized to the RFC 3966 format when
  appropriate. Instant messaging addresses SHOULD lose their whitespace and
  be converted to lower case when appropriate.
- Sections 2.4 and 4.1.1 say that reference URIs are canonicalized per
  RFC 3986 section 6.2.
- Section 4.1.1 refers to RFC 5646 language tags and to IANA time zone names
  without saying whether a well-formed but unregistered value is accepted.

How does the provider validate and store these values?

## Decision Drivers

- A value is judged by the rule of its own attribute, not by one generic rule
  for all strings or all URIs.
- The provider never picks a winner silently between conflicting values.
- Real provisioning clients send values outside suggestion lists; those
  values must survive unchanged.
- A new entry in an IANA registry never requires a library update to be
  accepted.
- Every SHOULD of these sections is implemented. A deviation exists only as
  a named client compatibility by opt-in per channel, as
  [D-058](D-058-never-let-a-record-replace-a-specification-duty.md) allows.

## Considered Options

- Attribute-specific rules with explicit rejections and no silent choice
- One generic rule per value type, with lenient acceptance

## Decision Outcome

Chosen option: "Attribute-specific rules with explicit rejections and no
silent choice", because each attribute keeps the meaning RFC 7643 gives it,
and every conflict a client sends is answered instead of being resolved behind
its back.

The provisions of this decision are:

- A reference value is checked against URI syntax, the attribute's
  `referenceTypes` and the profile together. `ResourceType.endpoint` stays an
  HTTP endpoint relative to the provider base; schema references and other
  permitted identifiers keep their identity without an invented HTTP alias.
  Relative references resolve against the provider base per RFC 3986. Storing
  or validating a reference never triggers a network request.
- A list in POST, PUT, a path-less or whole-attribute PATCH add or replace, or
  Bulk with more than one `primary: true` element returns HTTP 400
  `invalidValue`. A PATCH that sets `primary: true` on exactly one new or
  selected element resets `primary` on the other elements of the list.
- `canonicalValues` are published in discovery. A value that matches a
  canonical value except for letter case is stored and returned in the
  canonical spelling, such as `Work` as `work`. Values outside the list are
  accepted, stored and returned unchanged. Type, required, mutability,
  reference and format rules of the attribute still apply.
- The same `type` and `value` pair twice in one list of a schema where that is
  meaningful, such as `emails`, returns HTTP 400 `invalidValue`.
- A PATCH `replace` whose value filter selects several records replaces all
  of them, as RFC 7644 section 3.5.2.3 requires with SHALL. When records then
  share a `type` and `value` pair, the provider keeps one of them instead of
  answering HTTP 400, because RFC 7643 section 2.4 asks not to return a pair
  twice. The kept record is the first in list order; it takes the children of
  the merged records, and a replaced record's children, `primary` included,
  take precedence. Both rules are met this way, so no provider
  choice remains open. Lists whose children are kept in protected storage and
  pairs that already existed before the PATCH are not merged.
- An email value has its ASCII domain stored in lower case; the local part
  stays as sent, and a value without `@`, with an empty or a non-ASCII domain
  stays unchanged.
- A phone number that is a global number, a leading `+` with digits and the
  visual separators space, `-`, `.`, `(` and `)`, optionally after `tel:` and
  followed by RFC 3966 parameters such as `;ext=7`, is stored and returned as
  its RFC 3966 `tel` URI, for example `+1 (201) 555-0123` as
  `tel:+12015550123`. RFC 7643 section 4.1.2 asks with SHOULD to canonicalize
  the `value` itself; `display` stays as sent. Two spellings of one number
  with the same `type` are the same pair and return HTTP 400 `invalidValue`.
- A phone number without a leading `+`, such as `555-0123` or
  `(201) 555-0123`, stays as sent. Its RFC 3966 form is a local number that
  needs a phone context, and the country or the dialing context are not part
  of the value; the provider would have to guess them. The SHOULD applies
  "when appropriate", and a guessed country is not. A value with other
  characters, such as `x7` for an extension, stays as sent for the same
  reason.
- An instant messaging address is stored and returned without whitespace and
  in lower case.
- Reference URIs and URL attributes such as `profileUrl` and `photos.value`
  are stored and returned with the scheme and host in lower case. This is the
  case normalization of RFC 3986 section 6.2.2.1. The rest of the URI stays as
  sent.
- A channel that opts into the Entra compatibility profile of
  [D-004](D-004-select-client-conventions-per-connection.md) stores all
  these values as sent. Microsoft asks SCIM applications not to transform
  data received from Entra ID.
- `preferredLanguage` is read as an `Accept-Language` list, as RFC 7643
  section 4.1.1 refers to it: comma-separated language ranges with optional
  weights and the wildcard, for example `en-US, de;q=0.8, *;q=0.1`. `locale`
  is one RFC 5646 language tag, for example `en-US`; an underscore as in
  `en_US` is accepted as a separator. `timezone` follows the IANA naming
  rules. A well-formed value outside the registries is accepted as sent; a
  registered time zone name is stored in its registered spelling. Repeated
  variant or singleton subtags in `locale` return HTTP 400 `invalidValue`.

### Consequences

- Good, because identifiers such as schema URNs stay valid references while
  endpoints stay HTTP addressable.
- Good, because clients learn about a second primary or a duplicate pair
  instead of losing one value.
- Good, because unlisted types and new registry entries never fail a request.
- Good, because email domains, types, messaging addresses, URL hosts and
  global phone numbers compare the same way regardless of their spelling. Only
  an Entra channel gets these values back unchanged.
- Good, because a PATCH that replaces several selected records succeeds and
  never returns a pair twice.
- Bad, because the email rule differs between connections, so the same input
  is stored differently under the Entra profile.
- Bad, because a misspelled but well-formed language tag or time zone name is
  accepted.
- Bad, because a client receives some values in another spelling than it
  sent, and a filter on a phone number matches the stored `tel` form, not
  the spelling the client sent.

### Confirmation

Checks already performed by the test suites:

- `ScimIdentityJourneyTests.References` resolves a relative member reference
  to the user location.
- `ScimPatchApplicatorTests.Records` resets only the former primary when
  PATCH sets a selected entry primary; `ScimCustomCredentialTests.ListAdd`
  returns HTTP 400 for two primary entries in one value.
- `ScimResourceInputValidatorTests.Lists` rejects emails equal in type and
  value.
- `ScimUserAttributeHttpTests.Emails` stores an upper-case domain in lower
  case and keeps the local part for POST, PUT and PATCH, keeps values without
  an upper-case ASCII domain as sent, and keeps an email type outside the
  canonical values as sent; `ScimIdentityJourneyTests.EmailProfiles`
  canonicalizes the domain except on an Entra connection.
- `ScimIdentityLocaleWellFormednessTests` accepts well-formed unregistered
  language tags and time zone names, stores a registered time zone in its
  registered spelling, and rejects invalid syntax and repeated variants or
  singletons.

- `ScimResourceInputValidatorTests.PhoneNumbers` stores a global number,
  also with `tel:` or an extension parameter, as its `tel` URI and keeps
  `display` as sent; keeps local numbers and values with other characters as
  sent; rejects two spellings of one number with the same type; and keeps the
  value as sent on a connection that keeps values.
  `ScimIdentityJourneyTests.CanonicalValues` stores the `tel` URI over HTTP
  except on an Entra connection.
- `ScimUserAttributeHttpTests.EmailReplacement` replaces two selected work
  emails by one record, merges a replaced record into an unselected record
  with the same pair, keeping that record's `display` and the replacement's
  `primary`, and still returns
  HTTP 400 for the same pair twice in POST or PUT.
- `ScimResourceInputValidatorTests.CanonicalValues` stores a `type` of
  `Work` as `work` and keeps an unknown type as sent.
- The same class stores an upper-case scheme and host in lower case and
  keeps the path as sent.
- `ScimResourceInputValidatorTests.InstantMessaging` stores an address
  without whitespace and in lower case.
- These classes and `ScimIdentityJourneyTests.CanonicalValues` keep all these
  values as sent on an Entra connection.

## Pros and Cons of the Options

### Attribute-specific rules with explicit rejections and no silent choice

- Good, because each rule can cite the section it comes from.
- Good, because conflicts become visible to the client.
- Bad, because the rules are more numerous than a single generic check.

### One generic rule per value type, with lenient acceptance

- Good, because there would be fewer rules to implement and explain.
- Bad, because a generic HTTP rule for every reference would reject schema
  URNs, and a generic URI rule would accept endpoints that are not HTTP
  addressable.
- Bad, because lenient acceptance of two primary elements forces the provider
  to choose one silently.

## More Information

The case rules of the attributes themselves are recorded in
[D-022](D-022-resolve-conflicting-characteristics-of-the-core-schemas.md).
The compatibility profiles per connection are recorded in
[D-004](D-004-select-client-conventions-per-connection.md).

### Re-evaluation Triggers

- Microsoft changes its guidance on transforming data received from Entra ID.
- A supported client needs a registry check for language tags or time zones.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner as closed decisions of
  the project specification: the reference reading before implementation, the
  list rules on 2026-11-03, the email canonicalization with its Entra
  exception on 2026-12-10, replacing an earlier documented deviation that kept
  every email unchanged, and the language and time zone rules on 2026-12-06.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-20: Phone numbers, instant messaging addresses and URLs are
  canonicalized as RFC 7643 sections 2.4 and 4.1.2 ask. The earlier text
  covered only email values. The code and its tests are pending.
- 2026-12-20: The Entra email exception now applies per channel by opt-in, as
  D-004 defines.
- 2026-12-20: Canonicalization applies only where it is unambiguous. It covers
  types that match a canonical value except for case, URL schemes and hosts,
  and the tel display of global phone numbers. Entra channels keep these
  values as sent. The code and its tests are pending.
- 2026-12-21: The canonicalization of phone numbers, messaging addresses, types
  and URLs is implemented with its tests, including the Entra exception.
- 2026-12-22: A global phone number is stored as its `tel` URI in `value`
  instead of a generated `display`, since the SHOULD of RFC 7643 section 4.1.2
  names the value; local numbers stay as sent and the reason is recorded.
  Records that a PATCH `replace` makes share a pair are merged, so a replace
  of several selected records succeeds as RFC 7644 section 3.5.2.3 requires.
- 2026-12-24: The implementation references name the code of the stored values,
  which D-004 listed before.

### Implementation References

- [src/Doka.Scim.Protocol/Provisioning/ScimProvisioningFields.cs](../../src/Doka.Scim.Protocol/Provisioning/ScimProvisioningFields.cs)
- [src/Doka.Scim.Protocol/Resources/ScimIdentityLocale.cs](../../src/Doka.Scim.Protocol/Resources/ScimIdentityLocale.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimUserAttributeHttpTests.Emails.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimUserAttributeHttpTests.Emails.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.EmailProfiles.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.EmailProfiles.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.References.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.References.cs)
- [tests/Doka.Scim.Protocol.Tests/Resources/ScimResourceInputValidatorTests.Lists.cs](../../tests/Doka.Scim.Protocol.Tests/Resources/ScimResourceInputValidatorTests.Lists.cs)
- [tests/Doka.Scim.Protocol.Tests/Resources/ScimIdentityLocaleWellFormednessTests.cs](../../tests/Doka.Scim.Protocol.Tests/Resources/ScimIdentityLocaleWellFormednessTests.cs)
- [tests/Doka.Scim.Protocol.Tests/Patch/ScimPatchApplicatorTests.Records.cs](../../tests/Doka.Scim.Protocol.Tests/Patch/ScimPatchApplicatorTests.Records.cs)
- [tests/Doka.Scim.Protocol.Tests/Resources/ScimResourceInputValidatorTests.PhoneNumbers.cs](../../tests/Doka.Scim.Protocol.Tests/Resources/ScimResourceInputValidatorTests.PhoneNumbers.cs)
- [tests/Doka.Scim.Protocol.Tests/Resources/ScimResourceInputValidatorTests.CanonicalValues.cs](../../tests/Doka.Scim.Protocol.Tests/Resources/ScimResourceInputValidatorTests.CanonicalValues.cs)
- [tests/Doka.Scim.Protocol.Tests/Resources/ScimResourceInputValidatorTests.InstantMessaging.cs](../../tests/Doka.Scim.Protocol.Tests/Resources/ScimResourceInputValidatorTests.InstantMessaging.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.CanonicalValues.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.CanonicalValues.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimUserAttributeHttpTests.EmailReplacement.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimUserAttributeHttpTests.EmailReplacement.cs)

### Sources

- [RFC 7643, System for Cross-domain Identity Management: Core Schema](https://www.rfc-editor.org/rfc/rfc7643.html) (primary source; retrieved 2026-10-24). Sections 2.3.1, 2.3.7, 2.4, 4.1.1, 4.1.2 and 7.
- [RFC 3966, The tel URI for Telephone Numbers](https://www.rfc-editor.org/rfc/rfc3966.html) (primary source; retrieved 2026-12-20). Global numbers start with `+`, local numbers need a phone context.
- [RFC 7644, section 3.5.2.3, Replace Operation](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.5.2.3) (primary source; retrieved 2026-12-22). "all matching record values SHALL be replaced".
- [RFC 3986, section 6.2.2.1, Case Normalization](https://www.rfc-editor.org/rfc/rfc3986.html#section-6.2.2.1) (primary source; retrieved 2026-12-20). Scheme and host are case-insensitive and normalize to lower case.
- [RFC 5646, Tags for Identifying Languages](https://www.rfc-editor.org/rfc/rfc5646.html) (primary source; retrieved 2026-12-06). Syntax in section 2.1, variant and extension rules in sections 2.2.5 and 2.2.6.
- [RFC 5321, Simple Mail Transfer Protocol](https://www.rfc-editor.org/rfc/rfc5321.html) (primary source; retrieved 2026-12-15). The local part is case sensitive per section 2.4.
- [Theory and pragmatics of the tz code and data, Names of timezones](https://data.iana.org/time-zones/theory.html#naming) (primary source; retrieved 2026-12-06). Naming rules of time zone names.
- [Microsoft Learn, Tutorial - Develop a SCIM endpoint for user provisioning to apps from Microsoft Entra ID](https://learn.microsoft.com/en-us/entra/identity/app-provisioning/use-scim-to-provision-users-and-groups) (primary source; retrieved 2026-12-15). Transformations of data shouldn't happen between data from Microsoft Entra ID and data stored in the SCIM application.
