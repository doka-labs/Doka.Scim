# RFC conformance

Every section of the binding RFCs with the statements it makes and the tests that prove
them. The pages are generated from the files in `conformance/` and the built test
assemblies; run the conformance tests with `DOKA_SCIM_WRITE_CONFORMANCE=1` to
regenerate them.
An applicable statement counts as proven only after a recorded proof review with the
verdict proven, see
[D-059](../decisions/D-059-count-a-statement-as-covered-only-when-a-test-proves-it.md).
Every other applicable statement is open: its review found it not proven, or no review
is recorded.
[External SCIM testers](../reference/external-testers.md) shows the results of testers
from other projects and why some of their checks do not pass.

| RFC | Title | Sections | Statements | Not applicable | Proven | Open |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| [RFC 5789](rfc5789.md) | [PATCH Method for HTTP](https://www.rfc-editor.org/rfc/rfc5789.html) | 20 | 38 | 20 | 18 | 0 |
| [RFC 7396](rfc7396.md) | [JSON Merge Patch](https://www.rfc-editor.org/rfc/rfc7396.html) | 16 | 22 | 16 | 6 | 0 |
| [RFC 7642](rfc7642.md) | [System for Cross-domain Identity Management: Definitions, Overview, Concepts, and Requirements](https://www.rfc-editor.org/rfc/rfc7642.html) | 38 | 85 | 30 | 55 | 0 |
| [RFC 7643](rfc7643.md) | [System for Cross-domain Identity Management: Core Schema](https://www.rfc-editor.org/rfc/rfc7643.html) | 62 | 346 | 44 | 302 | 0 |
| [RFC 7644](rfc7644.md) | [System for Cross-domain Identity Management: Protocol](https://www.rfc-editor.org/rfc/rfc7644.html) | 70 | 355 | 58 | 297 | 0 |
| [RFC 8935](rfc8935.md) | [Push-Based Security Event Token (SET) Delivery Using HTTP](https://www.rfc-editor.org/rfc/rfc8935.html) | 32 | 69 | 32 | 37 | 0 |
| [RFC 8936](rfc8936.md) | [Poll-Based Security Event Token (SET) Delivery Using HTTP](https://www.rfc-editor.org/rfc/rfc8936.html) | 35 | 84 | 28 | 56 | 0 |
| [RFC 9110](rfc9110.md) | [HTTP Semantics](https://www.rfc-editor.org/rfc/rfc9110.html) | 310 | 428 | 326 | 102 | 0 |
| [RFC 9457](rfc9457.md) | [Problem Details for HTTP APIs](https://www.rfc-editor.org/rfc/rfc9457.html) | 30 | 48 | 32 | 16 | 0 |
| [RFC 9651](rfc9651.md) | [Structured Field Values for HTTP](https://www.rfc-editor.org/rfc/rfc9651.html) | 72 | 88 | 55 | 33 | 0 |
| [RFC 9865](rfc9865.md) | [Cursor-Based Pagination of System of Cross-domain Identity Management (SCIM) Resources](https://www.rfc-editor.org/rfc/rfc9865.html) | 27 | 91 | 30 | 61 | 0 |
| [RFC 9944](rfc9944.md) | [Device Schema Extensions to the System for Cross-Domain Identity Management (SCIM) Model](https://www.rfc-editor.org/rfc/rfc9944.html) | 76 | 181 | 47 | 134 | 0 |
| [RFC 9967](rfc9967.md) | [System for Cross-Domain Identity Management (SCIM) Profile for Security Event Tokens (SETs)](https://www.rfc-editor.org/rfc/rfc9967.html) | 44 | 142 | 37 | 105 | 0 |
| [draft-ietf-httpapi-idempotency-key-header-09](draft-ietf-httpapi-idempotency-key-header-09.md) | [The Idempotency-Key HTTP Header Field (Internet-Draft, not an RFC)](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09) | 30 | 46 | 27 | 19 | 0 |
