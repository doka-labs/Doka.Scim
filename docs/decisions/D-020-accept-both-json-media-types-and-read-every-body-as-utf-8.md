---
id: D-020
status: implemented
date: 2026-12-17
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Request and response media types of the SCIM endpoints and the handling of a charset parameter"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-020 -- Accept both JSON media types and read every body as UTF-8

## Context and Problem Statement

RFC 7644 registers `application/scim+json`, requires providers to support
`Accept: application/scim+json` and recommends support for
`Accept: application/json`. It defaults to `application/scim+json` and mentions
other formats and a `.scim` URI suffix without defining them. Clients send
either media type, sometimes with parameters such as `charset=iso-8859-1`. RFC
8259 requires JSON exchanged between systems to be UTF-8 and defines no
`charset` parameter for `application/json`; adding one has no effect on
compliant recipients.

Which request media types does the provider accept, which media type does it
answer with, and what does a `charset` parameter change?

## Decision Drivers

- Clients that send `application/json`, as older SCIM clients do, work
  without configuration.
- A body is always validated as UTF-8 JSON, whatever its label claims; there
  is no second decoder and no silent recoding.
- A request in a format the provider does not read is rejected before any
  effect. The status tells the client which formats it accepts.
- A client that accepts only `application/json` still receives a response.

## Considered Options

- Accept both JSON media types, ignore the charset label, answer by Accept
  without HTTP 406
- Accept only `application/scim+json`
- Honor the charset label and decode other encodings

## Decision Outcome

Chosen option: "Accept both JSON media types, ignore the charset label, answer
by Accept without HTTP 406", because of three effects. It serves every client
that sends JSON under either registered name. It keeps UTF-8 validation as the
single decoding rule. It never refuses a response for content negotiation alone.

The provisions of this decision are:

- A request body labeled `application/scim+json` or `application/json`, in
  any letter case and with any parameters, or sent without a Content-Type, is
  read. Any other media type, including a missing type with an empty label,
  `text/json` or an XML type, returns HTTP 415; a PATCH rejection advertises
  `Accept-Patch`.
- A `charset` parameter on a supported media type is ignored, whatever its
  syntactically valid label says. The body must be valid UTF-8 JSON and valid
  SCIM; invalid UTF-8 returns HTTP 400 `invalidSyntax`. One UTF-8 byte order
  mark is accepted, a repeated one is rejected.
- A response is `application/scim+json` without parameters. It is
  `application/json` without parameters only when the Accept header gives
  `application/scim+json` the quality zero, directly or through a wildcard,
  and admits `application/json`. Accept ranges with a parameter other than
  `q`, such as `application/json; charset=utf-8`, are not considered. The
  provider never answers HTTP 406 and ignores `Accept-Charset`.
- The `.scim` URI suffix that RFC 7644 mentions is not offered: a path with
  the suffix returns HTTP 404 without effect.
- The separate SET media types of push and poll keep their own rules.

### Consequences

- Good, because both names of the same JSON format work for requests and
  responses.
- Good, because UTF-8 validation is the only decoding path, so a mislabeled
  body is judged by its bytes and never recoded.
- Good, because the response varies by Accept and the validator differs per
  media type, so caches keep the two representations apart.
- Bad, because a client that really sends ISO-8859-1 with a matching label
  receives HTTP 400 for non-ASCII content instead of a decoded body.
- Bad, because the provider ignores labels a client may rely on, which a
  stricter reading of HTTP could treat as unsupported.

### Confirmation

Checks already performed by the test suites:

- `ScimRequestMediaTypeTests` covers every write entry. `text/plain` and an
  empty type return HTTP 415 without effect, while `application/json` and no
  type are processed. HTTP 415 also answers `application/xml`,
  `application/scim+xml`, `application/jsonx`, `json`,
  `text/plain, application/json` and `text/json; charset=utf-8`. Processed are
  `application/scim+json`, upper-case spellings,
  `application/json; charset=iso-8859-1` and
  `application/scim+json; profile=other`.
- `ScimResponseMediaTypeTests` shows that an Accept admitting only
  `application/json`, including `*/*;q=0.1, application/scim+json;q=0`, is
  answered as `application/json` without parameters. No Accept, `text/plain`,
  `*/*`, `application/*`, a preference for both and
  `application/json; charset=utf-8` are answered as `application/scim+json`.
- `ScimSearchHttpTests.MediaTypes` negotiates searches with an
  `Accept-Charset` that excludes UTF-8 and checks the `Vary: Accept` header.
- `ScimSuffixPathTests` shows that paths with the `.scim` suffix return
  HTTP 404 without effect while the same path without the suffix returns
  HTTP 200.
- `ScimIdentityJourneyTests.RequestEncoding` shows that invalid UTF-8 under a
  JSON media type returns HTTP 400 `invalidSyntax` and commits nothing. One byte
  order mark is accepted and a repeated one is rejected. The same bytes as
  `text/plain` return HTTP 415.

## Pros and Cons of the Options

### Accept both JSON media types, ignore the charset label, answer by Accept without HTTP 406

- Good, because it follows the RFC 7644 default and its recommendation for
  `application/json`.
- Good, because RFC 8259 states that a charset parameter has no effect on
  compliant recipients.
- Bad, because clients get no feedback that their charset label is ignored.

### Accept only `application/scim+json`

- Good, because only the registered SCIM media type would be in use.
- Bad, because clients that send `application/json`, which RFC 7644 notes
  older SCIM clients use informally, would fail with HTTP 415.

### Honor the charset label and decode other encodings

- Good, because a client that labels a non-UTF-8 body correctly would be read.
- Bad, because RFC 8259 requires UTF-8 between systems. A second decoder would
  accept bodies that are not valid JSON text. It would add a recoding path with
  its own security review.

## More Information

The media type decides the HTTP validator of a response, as recorded in
[D-009](D-009-version-each-authorized-representation.md).

### Re-evaluation Triggers

- A supported client requires HTTP 406 for an Accept the provider cannot
  meet.
- A supported client sends JSON in an encoding other than UTF-8.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner on 2026-11-03 as two decisions of
  the project specification. They are the media type rules and the later
  replacement of their charset rejection by ignoring the charset label.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.

### Implementation References

- [src/Doka.AspNetCore.Scim/ScimHttpResponse.cs](../../src/Doka.AspNetCore.Scim/ScimHttpResponse.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimSuffixPathTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimSuffixPathTests.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimRequestMediaTypeTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimRequestMediaTypeTests.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimResponseMediaTypeTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimResponseMediaTypeTests.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.RequestEncoding.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.RequestEncoding.cs)

### Sources

- [RFC 7644, section 3.8, Data Input/Output Formats](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.8) (primary source; retrieved 2026-10-24). MUST support `application/scim+json`, SHOULD support `application/json`, default `application/scim+json`.
- [RFC 7644, section 8.1, Media Type Registration](https://www.rfc-editor.org/rfc/rfc7644.html#section-8.1) (primary source; retrieved 2026-10-24). No parameters for `application/scim+json`, older clients use `application/json`.
- [RFC 8259, section 8.1, Character Encoding](https://www.rfc-editor.org/rfc/rfc8259.html#section-8.1) (primary source; retrieved 2026-12-15). UTF-8 between systems, a parser MAY ignore a byte order mark.
- [RFC 8259, section 11, IANA Considerations](https://www.rfc-editor.org/rfc/rfc8259.html#section-11) (primary source; retrieved 2026-12-15). No charset parameter is defined and adding one has no effect on compliant recipients.
