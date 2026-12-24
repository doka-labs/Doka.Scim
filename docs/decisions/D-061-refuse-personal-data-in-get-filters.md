---
id: D-061
status: implemented
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Which filters of a GET search count as personal data and how the provider answers them"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-061 -- Refuse personal data in GET filters

## Context and Problem Statement

URLs reach the logs of hosts, proxies and browsers. RFC 7644 section 7.5.2 says
that a server SHOULD answer a GET with HTTP 403 when its filter contains
sensitive or confidential personal information. The client then sends the same
filter in the body of a POST search. The RFC does not say which values count as
personal. Which filters does the provider refuse in a URL?

## Decision Drivers

- Personal data stays out of URLs and their logs.
- A client learns from the answer how to repeat the search.
- Filters without personal data keep working through GET.
- A host can protect attributes that only it knows.

## Considered Options

- Refuse a defined set of personal attributes
- Accept every filter and leave the logs to the host
- Refuse every filter in a URL

## Decision Outcome

Chosen option: "Refuse a defined set of personal attributes", because it follows
the recommendation of RFC 7644 section 7.5.2 and keeps harmless filters usable.

The provisions of this decision are:

- A GET search whose filter compares personal data of a core `User` returns HTTP
  403 with `scimType` `sensitive`. The same filter is accepted in the body of a
  POST search.
- Personal data means every sub-attribute of `name` and `addresses` except
  `type` and `primary`. It also means the `value` and `display` of `emails`,
  `phoneNumbers` and `ims`.
- A `userName` literal that contains `@` counts as personal data, since such a
  user name is usually an email address. A plain `userName`, `type` values and
  other attributes stay allowed in a URL.
- A host marks further attributes through `ScimSearchGrant.RestrictsUriFilter`,
  such as extension attributes that hold addresses.
- Passwords follow
  [D-032](D-032-gate-password-equality-searches-by-grant-and-candidate-budgets.md).
- The only exception is the user lookup of an Entra or Okta channel, which
  [D-027](D-027-limit-client-conventions-to-named-profiles-and-agreements.md)
  defines.

### Consequences

- Good, because clients have no reason to put personal data where logs and
  proxies keep it.
- Bad, because a client that filters by an email-shaped user name through GET
  receives HTTP 403 and has to use POST search.
- Bad, because the lookup of an Entra or Okta channel leaves email addresses in
  URLs. The host must protect or shorten the URLs in its logs and proxies.

### Confirmation

Checks already performed by the test suites:

- `ScimSearchHttpTests.UriPrivacy` returns HTTP 403 `sensitive` for GET filters
  on `name`, `addresses`, `phoneNumbers`, `ims` and `emails` values. The same
  applies to a `userName` with `@` in any letter case of the name.
- `ScimSearchHttpTests.UriPrivacy` accepts a plain `userName`, `displayName` and
  `type` filters.
- `ScimSearchHttpTests.BodyPrecedence` refuses the same personal filters and
  host-restricted attributes in a URL without echoing the literal. It accepts
  them in the body of a POST search.

## Pros and Cons of the Options

### Refuse a defined set of personal attributes

- Good, because the set is known and a host can extend it.
- Bad, because the provider cannot recognize personal data in other attributes.

### Accept every filter and leave the logs to the host

- Good, because every client can search through GET.
- Bad, because it ignores the recommendation of RFC 7644 section 7.5.2.

### Refuse every filter in a URL

- Good, because no filter value reaches a log.
- Bad, because filters on harmless attributes would fail for clients that only
  use GET.

## More Information

[Search](../reference/search.md) describes the behavior for clients and hosts.

### Re-evaluation Triggers

- A revision of RFC 7644 names the values that count as personal.
- The core `User` schema gains an attribute with personal data.

### Decision History

- 2026-12-24: Decision recorded with status accepted.
- 2026-12-24: Status changed from accepted to implemented.
- 2026-12-24: The rule moved into this record from
  [D-040](D-040-share-audit-transport-and-transfer-duties-with-the-host.md),
  which held it since 2026-12-22. Behavior is unchanged.

### Implementation References

- [src/Doka.Scim.Protocol/Search/ScimSearchPrivacy.cs](../../src/Doka.Scim.Protocol/Search/ScimSearchPrivacy.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Search/ScimSearchHttpTests.UriPrivacy.cs](../../tests/Doka.AspNetCore.Scim.Tests/Search/ScimSearchHttpTests.UriPrivacy.cs)

### Sources

- [RFC 7644, section 7.5.2, Disclosure of Sensitive Information in URIs](https://www.rfc-editor.org/rfc/rfc7644.html#section-7.5.2) (primary source; retrieved 2026-12-22). Servers SHOULD answer GET filters with sensitive or confidential personal information with HTTP 403.
