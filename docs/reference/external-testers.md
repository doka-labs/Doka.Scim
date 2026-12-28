# External SCIM testers

Four external SCIM testers check the reference host of Doka.Scim. The report of
the checks shows what they confirm. This page covers the rest: each result that
does not pass is judged against the RFC text and listed here with its reason. A
result without an entry counts as a possible defect of Doka.Scim until it is
judged.

The testers run against three profiles of the host. The standard profile answers
synchronously. The extended profile also offers asynchronous requests, security
events and a required extension on Group. The entra profile is the standard
profile with clients that use the Entra compatibility profile. A check can
appear in several profiles, so the columns cannot be added up.

Each reason also states what was measured on 2026-12-22. Corrected copies of the
testers and an intermediary between tester and host changed only the test data
or the defects named here. Some checks ran against a variant of the host. That
variant publishes the two documentation links, lets the client write externalId
on TestResource and allows password comparisons. The copies and the variant are
not part of this repository. An own request shows how the provider behaves;
whether that is right follows from the quoted RFC text.

The testers cover RFC 7642, RFC 7643, RFC 7644, RFC 9865 and RFC 9967, each of
them only in part. None of them checks the Device and EndpointApp resources of
RFC 9944. The [RFC conformance pages](../conformance/README.md) list the tests
of Doka.Scim for every RFC, RFC 9944 included.

This page is generated from `eng/external-testers/report/known-deviations.json`.
[Update the known deviations](../guides/testing.md#update-the-known-deviations)
describes how to change it.

## Testers

| Tester | Checks that do not pass, standard | Checks that do not pass, extended | Checks that do not pass, entra |
| --- | ---: | ---: | ---: |
| [scimsandbox/scim-validator](https://github.com/scimsandbox/scim-validator) | 72 | 46 | 63 |
| [scim2-tester via scim2-cli](https://github.com/python-scim/scim2-tester) | 40 | 43 | 40 |
| [scim2/test-suite](https://github.com/scim2/test-suite) | 5 | 9 | 5 |
| [Okta SCIM 2.0 spec test](https://developer.okta.com/docs/guides/scim-provisioning-integration-prepare/main/) | 0 | 0 | 0 |

## Overview

| Reason | Kind | Checks, standard | Checks, extended | Checks, entra |
| --- | --- | ---: | ---: | ---: |
| [Unassigned attribute that is always returned](#always-returned-unassigned) | Defects of a tester | 10 | 10 | 10 |
| [Random text in a date attribute](#no-date-time-generator) | Defects of a tester | 7 | 7 | 7 |
| [Optional documentation links that the host does not publish](#optional-uri-absent) | Defects of a tester | 2 | 2 | 2 |
| [Absolute member reference joined to the base URL](#absolute-member-reference) | Defects of a tester | 1 | 0 | 1 |
| [Client library rejects its own meta object](#client-meta-class) | Defects of a tester | 1 | 1 | 1 |
| [Random text in attributes with a prescribed format](#random-user-values) | Invalid test data | 18 | 18 | 18 |
| [Emoji in a user name](#emoji-in-user-name) | Invalid test data | 2 | 2 | 2 |
| [Random values in generated users and groups](#random-resource-values) | Invalid test data | 2 | 2 | 2 |
| [Random bytes as an X.509 certificate](#random-certificate-bytes) | Invalid test data | 1 | 1 | 1 |
| [Filter on personal data in a GET request](#personal-data-in-get-filter) | Expectations the RFC does not state | 15 | 15 | 2 |
| [Provisioning events in the completion token](#events-in-completion) | Expectations the RFC does not state | 0 | 7 | 0 |
| [URL of each operation in an asynchronous Bulk request](#bulk-operation-url) | Expectations the RFC does not state | 0 | 5 | 0 |
| [Group created without its required extension](#group-without-required-extension) | Expectations the RFC does not state | 0 | 5 | 0 |
| [Password comparison in a GET request](#password-in-get-filter) | Expectations the RFC does not state | 2 | 2 | 2 |
| [Email type that the client did not send](#email-type-not-invented) | Expectations the RFC does not state | 1 | 1 | 1 |
| [Filter on a discovery endpoint](#filter-on-discovery) | Expectations the RFC does not state | 1 | 1 | 1 |
| [Pagination method inferred from the members of a page](#pagination-members) | Expectations the RFC does not state | 1 | 1 | 1 |
| [Phone number returned in its canonical form](#phone-number-canonicalized) | Expectations the RFC does not state | 1 | 1 | 0 |
| [Weak entity tag demanded in meta.version](#weak-tag-in-meta-version) | Expectations the RFC does not state | 1 | 1 | 1 |
| [Immutable attribute on User or Group](#immutable-attribute) | Limits of a tester | 4 | 4 | 4 |
| [Attribute returned only on request](#request-returned-attribute) | Limits of a tester | 1 | 1 | 1 |
| [Discovery attribute of RFC 9967 unknown to the client library](#security-events-attribute-unknown) | Limits of a tester | 0 | 1 | 0 |
| [No asynchronous requests or security events in the standard profile](#no-async-or-events) | Optional features not in use | 37 | 0 | 37 |
| [Default value for active](#default-active-value) | Optional features not in use | 1 | 1 | 1 |
| [Display label of a group member](#member-display-label) | Optional features not in use | 1 | 1 | 1 |
| [Complex object within a sub-attribute](#nested-complex-attribute) | Optional features not in use | 1 | 1 | 1 |
| [No resource type with a required extension in the standard profile](#no-required-extension) | Optional features not in use | 1 | 0 | 1 |
| [Strong entity tag where the check wants a weak one](#strong-entity-tag) | Optional features not in use | 1 | 1 | 1 |
| [Extension URN alone as a PATCH path](#bare-extension-path) | Decisions of Doka.Scim | 4 | 5 | 4 |
| [Contact value kept as sent under the Entra profile](#entra-values-as-sent) | Decisions of Doka.Scim | 0 | 0 | 3 |
| [Second work email address under the Entra profile](#entra-one-work-email) | Decisions of Doka.Scim | 0 | 0 | 2 |
| [Removal of a required extension by its URN alone](#bare-required-extension-path) | Decisions of Doka.Scim | 0 | 1 | 0 |
| All | | 117 | 98 | 108 |

## Defects of a tester

The tester itself is wrong: a bug in its code or its client library.

<a id="always-returned-unassigned"></a>

### Unassigned attribute that is always returned

The client never sets the optional alwaysReturnedAttr, and the provider omits
the unassigned attribute. The library scim2-models treats returned='always' as
'must have a value' and rejects the response. RFC 7643 lets unassigned
attributes be omitted; 'always' means the attribute is returned regardless of
the attributes parameter.

**Measured:** 8 of the 10 checks pass when a copy of the tester sets the
attribute, 3 of them against the variant of the host. The other 2 then compare
the sent text with a converted date and binary value, and miss requestOnlyAttr
although the response carries it.

> always The attribute is always returned, regardless of the contents of the
> "attributes" parameter. For example, "id" is always returned to identify a SCIM
> resource.
>
> [RFC 7643 section 7, lines 1778-1780](https://www.rfc-editor.org/rfc/rfc7643.txt)

> Unassigned attributes, the null value, or an empty array (in the case of a
> multi-valued attribute) SHALL be considered to be equivalent in "state".
> Assigning an attribute with the value "null" or an empty array (in the case of
> multi-valued attributes) has the effect of making the attribute "unassigned".
> When a resource is expressed in JSON format, unassigned attributes, although
> they are defined in schema, MAY be omitted for compactness.
>
> [RFC 7643 section 2.5, lines 681-687](https://www.rfc-editor.org/rfc/rfc7643.txt)

<details>
<summary>10 checks of scim2-tester via scim2-cli: FAIL in standard, extended and entra</summary>

- `check_add_attribute[TestResource]`
- `check_remove_required_attribute[TestResource]`
- `check_replace_attribute[TestResource]`
- `object_creation[TestResource]`
- `object_deletion[TestResource]`
- `object_query[TestResource]`
- `object_query_without_id[TestResource]`
- `object_replacement[TestResource]`
- `object_replacement_with_invalid_syntax[TestResource]`
- `object_replacement_without_required_attribute[TestResource]`

</details>

- Reported to the tester: <https://github.com/python-scim/scim2-models/issues/212>
- [scim2-models base.py (\_check\_returnability)](https://github.com/python-scim/scim2-models/blob/0.12.7/scim2_models/base.py), retrieved 2026-12-22

<a id="no-date-time-generator"></a>

### Random text in a date attribute

scim2-tester has no value generator for dateTime attributes and fills
dateTimeAttr with a UUID string. Its own model then rejects the value before any
request is sent.

**Measured:** 6 of the 7 checks pass when a copy of the tester sends a valid
date, against the variant of the host. The last one then removes the optional
alwaysReturnedAttr and still expects a value, as described for the unassigned
attribute.

> A DateTime value (e.g., 2008-01-23T04:56:22Z). The attribute value MUST be
> encoded as a valid xsd:dateTime as specified in Section 3.3.7 of \[XML-Schema\]
> and MUST include both a date and a time.
>
> [RFC 7643 section 2.3.5, lines 526-528](https://www.rfc-editor.org/rfc/rfc7643.txt)

<details>
<summary>7 checks of scim2-tester via scim2-cli: FAIL in standard, extended and entra</summary>

- `check_remove_attribute[TestResource]`
- `object_list_with_attributes[TestResource]`
- `object_list_with_excluded_attributes[TestResource]`
- `object_query_with_attributes[TestResource]`
- `object_query_with_excluded_attributes[TestResource]`
- `search_with_attributes[TestResource]`
- `search_with_excluded_attributes[TestResource]`

</details>

- Reported to the tester: <https://github.com/python-scim/scim2-tester/issues/81>
- [scim2-tester filling.py](https://github.com/python-scim/scim2-tester/blob/0.6.6/scim2_tester/filling.py), retrieved 2026-12-22

<a id="optional-uri-absent"></a>

### Optional documentation links that the host does not publish

specUri and documentationUri are OPTIONAL and the reference host publishes
neither. The check ends its expect block with present.each { ... }. Spock
evaluates that expression as a condition, and an empty list is false in Groovy.
The check therefore fails exactly when the optional member is absent.

**Measured:** Both checks pass with the unchanged tester against a variant of
the host that publishes the two links. An intermediary forwards filters as a
POST search.

> specUri An HTTP-addressable URL pointing to the authentication scheme's
> specification. OPTIONAL. documentationUri An HTTP-addressable URL pointing to
> the authentication scheme's usage documentation. OPTIONAL.
>
> [RFC 7643 section 5, lines 1596-1600](https://www.rfc-editor.org/rfc/rfc7643.txt)

<details>
<summary>2 checks of scimsandbox/scim-validator: FAIL in standard, extended and entra</summary>

- `RFC7643-5-1b1ef1`
- `RFC7643-5-ea5a12`

</details>

- [scim-validator Rfc7643ServiceProviderConfigSpec](https://github.com/scimsandbox/scim-validator/blob/0f626c5a42d8b32ab0e063930248e0973050b38e/src/main/groovy/de/palsoftware/scim/validator/specs/Rfc7643ServiceProviderConfigSpec.groovy), retrieved 2026-12-22

<a id="absolute-member-reference"></a>

### Absolute member reference joined to the base URL

The member $ref is the absolute URL of the User. The suite's client joins
BaseURL and path in every request, so it requests BaseURL + '/' + the absolute
URL and receives 404; GET on the $ref itself returns the User.

**Measured:** The check passes with the unchanged tester when an intermediary
corrects the URL that the client joins wrongly.

> The value MUST be the absolute or relative URI of the target resource.
>
> [RFC 7643 section 2.3.7, lines 552-553](https://www.rfc-editor.org/rfc/rfc7643.txt)

> A reference URI MUST be to an HTTP-addressable resource. An HTTP client
> performing a GET operation on a reference URI MUST receive the target resource
> or an appropriate HTTP response code.
>
> [RFC 7643 section 2.3.7, lines 577-579](https://www.rfc-editor.org/rfc/rfc7643.txt)

<details>
<summary>1 check of scim2/test-suite: FAIL in standard and entra</summary>

- `RFC7643-2.3.7-L578`

</details>

- Reported to the tester: <https://github.com/scim2/test-suite/issues/2>
- [scim2/test-suite scim/client.go](https://github.com/scim2/test-suite/blob/3d80a46970a02ce114efeeb38f3f112b5d736d16/scim/client.go), retrieved 2026-12-22
- [scim2/test-suite spec/rfc7643\_2\_3.go](https://github.com/scim2/test-suite/blob/3d80a46970a02ce114efeeb38f3f112b5d736d16/spec/rfc7643_2_3.go), retrieved 2026-12-22

<a id="client-meta-class"></a>

### Client library rejects its own meta object

The response to GET /Groups/{id}?attributes=externalId omits meta, as RFC 7643
allows for a returned default attribute that was not requested. It carries an
ETag header. scim2-client then assigns a scim2\_models Meta() to the resource.
However, the Group model generated from /Schemas (which lists the common
attribute meta) expects its own generated Meta class, so pydantic rejects the
assignment locally.

**Measured:** The check passes when a copy of the client library creates the
Meta class of the generated model.

> default The attribute is returned by default in all SCIM operation responses
> where attribute values are returned. If the GET request "attributes" parameter
> is specified, attribute values are only returned if the attribute is named in
> the "attributes" parameter. DEFAULT.
>
> [RFC 7643 section 7, lines 1799-1803](https://www.rfc-editor.org/rfc/rfc7643.txt)

> For backward compatibility, some existing schema definitions MAY list common
> attributes as part of the schema.
>
> [RFC 7643 section 3.1, lines 859-860](https://www.rfc-editor.org/rfc/rfc7643.txt)

<details>
<summary>1 check of scim2-tester via scim2-cli: FAIL in standard, extended and entra</summary>

- `object_query_with_attributes[Group]`

</details>

- Reported to the tester: <https://github.com/python-scim/scim2-models/issues/213>
- [scim2-client client.py (\_set\_version\_from\_etag)](https://github.com/python-scim/scim2-client/blob/0.14.1/scim2_client/client.py), retrieved 2026-12-22
- [scim2-models resources/schema.py](https://github.com/python-scim/scim2-models/blob/0.12.7/scim2_models/resources/schema.py), retrieved 2026-12-22

## Invalid test data

The tester sends values the RFC forbids, so a rejection is the correct answer.

<a id="random-user-values"></a>

### Random text in attributes with a prescribed format

scim2-tester fills every writable User attribute with a UUID string (and
x509Certificates with 16 random bytes). preferredLanguage, locale, timezone,
addresses.country and x509Certificates have formats the RFC prescribes. The
provider therefore answers 400 invalidValue before the check reaches its own
assertion.

**Measured:** 17 of the 18 checks pass when a copy of the tester sends valid
values, 2 of them against the variant of the host. In the last one every single
attribute passes. Only the two paths that are a bare schema URN fail, as
described for the bare extension path.

> The format of the value is the same as the HTTP Accept-Language header field
> (not including "Accept-Language:") and is specified in Section 5.3.5 of
> \[RFC7231\].
>
> [RFC 7643 section 4.1.1, lines 1113-1115](https://www.rfc-editor.org/rfc/rfc7643.txt)

> A valid value is a language tag as defined in \[RFC5646\]. Computer languages
> are explicitly excluded.
>
> [RFC 7643 section 4.1.1, lines 1134-1135](https://www.rfc-editor.org/rfc/rfc7643.txt)

> timezone The User's time zone, in IANA Time Zone database format \[RFC6557\],
> also known as the "Olson" time zone database format \[Olson-TZ\] (e.g.,
> "America/Los\_Angeles").
>
> [RFC 7643 section 4.1.1, lines 1152-1155](https://www.rfc-editor.org/rfc/rfc7643.txt)

> country The country name component. When specified, the value MUST be in ISO
> 3166-1 "alpha-2" code format \[ISO3166\]; e.g., the United States and Sweden are
> "US" and "SE", respectively.
>
> [RFC 7643 section 4.1.2, lines 1321-1323](https://www.rfc-editor.org/rfc/rfc7643.txt)

> x509Certificates A list of certificates associated with the resource (e.g., a
> User). Each value contains exactly one DER-encoded X.509 certificate (see
> Section 4 of \[RFC5280\]), which MUST be base64 encoded per Section 4 of
> \[RFC4648\]. A single value MUST NOT contain multiple certificates and so does
> not contain the encoding "SEQUENCE OF Certificate" in any guise.
>
> [RFC 7643 section 4.1.2, lines 1375-1381](https://www.rfc-editor.org/rfc/rfc7643.txt)

<details>
<summary>18 checks of scim2-tester via scim2-cli: FAIL in standard, extended and entra</summary>

- `check_add_attribute[User][addresses]`
- `check_add_attribute[User][locale]`
- `check_add_attribute[User][preferredLanguage]`
- `check_add_attribute[User][timezone]`
- `check_add_attribute[User][x509Certificates]`
- `check_remove_attribute[User]`
- `check_replace_attribute[User][addresses]`
- `check_replace_attribute[User][locale]`
- `check_replace_attribute[User][preferredLanguage]`
- `check_replace_attribute[User][timezone]`
- `check_replace_attribute[User][x509Certificates]`
- `object_list_with_attributes[User]`
- `object_list_with_excluded_attributes[User]`
- `object_query_with_attributes[User]`
- `object_query_with_excluded_attributes[User]`
- `object_replacement[User]`
- `search_with_attributes[User]`
- `search_with_excluded_attributes[User]`

</details>

- Reported to the tester: <https://github.com/python-scim/scim2-tester/issues/80>
- Decision: [D-023](../decisions/D-023-validate-references-lists-and-language-values-by-their-own-rules.md)
- [scim2-tester filling.py](https://github.com/python-scim/scim2-tester/blob/0.6.6/scim2_tester/filling.py), retrieved 2026-12-22

<a id="emoji-in-user-name"></a>

### Emoji in a user name

The UTF-8 is decoded correctly; the user name carries an emoji (U+1F600 or
U+1F680). RFC 7644 section 5 binds userName to the PRECIS rules of RFC 7613,
whose IdentifierClass disallows symbols, so the provider answers 400
invalidValue.

**Measured:** Both checks pass when a copy of the tester sends a rare Chinese
character, also four bytes long in UTF-8, in place of the emoji. An intermediary
forwards its filter as a POST search.

> Servers MUST accept requests and be able to return JSON-structured responses
> using UTF-8 encoding \[RFC3629\].
>
> [RFC 7644 section 3.8, lines 3537-3538](https://www.rfc-editor.org/rfc/rfc7644.txt)

> Before comparing or evaluating the uniqueness of a "userName" or "password"
> attribute, service providers MUST use the preparation, enforcement, and
> comparison of internationalized strings (PRECIS) preparation and comparison
> rules described in Sections 3 and 4, respectively, of \[RFC7613\], which is
> based on the PRECIS framework ...
>
> [RFC 7644 section 5, lines 4213-4217](https://www.rfc-editor.org/rfc/rfc7644.txt)

<details>
<summary>2 checks of scimsandbox/scim-validator: FAIL in standard, extended and entra</summary>

- `RFC7644-3.8-325a8b`
- `RFC7644-3.8-677ce9`

</details>

- Decision: [D-031](../decisions/D-031-compare-strings-by-unicode-rules-and-user-names-by-precis.md)
- [scim-validator Rfc7644FormatsSpec](https://github.com/scimsandbox/scim-validator/blob/0f626c5a42d8b32ab0e063930248e0973050b38e/src/main/groovy/de/palsoftware/scim/validator/specs/Rfc7644FormatsSpec.groovy), retrieved 2026-12-22
- [RFC 7613, PRECIS user names](https://www.rfc-editor.org/rfc/rfc7613.txt), retrieved 2026-12-22

<a id="random-resource-values"></a>

### Random values in generated users and groups

The fuzzed POST /Users and POST /Groups fill every writable attribute with
random values. The values for country, locale, preferredLanguage, timezone and
x509Certificates ignore their RFC formats, and members name no existing
resource. The provider answers 400 invalidValue, so the check never reaches its
assertion. In addition, the suite's IsValidAttrName omits '$' from nameChar.

**Measured:** Both checks pass when a copy of the tester sends valid values and
leaves out members that do not exist. An intermediary corrects the wrongly
joined URL.

> Attribute names MUST conform to the following ABNF rules: ATTRNAME = ALPHA
> \*(nameChar) nameChar = "$" / "-" / "\_" / DIGIT / ALPHA
>
> [RFC 7643 section 2.1, lines 369-372](https://www.rfc-editor.org/rfc/rfc7643.txt)

> The format of the value is the same as the HTTP Accept-Language header field
> (not including "Accept-Language:") and is specified in Section 5.3.5 of
> \[RFC7231\].
>
> [RFC 7643 section 4.1.1, lines 1113-1115](https://www.rfc-editor.org/rfc/rfc7643.txt)

> A valid value is a language tag as defined in \[RFC5646\]. Computer languages
> are explicitly excluded.
>
> [RFC 7643 section 4.1.1, lines 1134-1135](https://www.rfc-editor.org/rfc/rfc7643.txt)

> timezone The User's time zone, in IANA Time Zone database format \[RFC6557\],
> also known as the "Olson" time zone database format \[Olson-TZ\] (e.g.,
> "America/Los\_Angeles").
>
> [RFC 7643 section 4.1.1, lines 1152-1155](https://www.rfc-editor.org/rfc/rfc7643.txt)

> country The country name component. When specified, the value MUST be in ISO
> 3166-1 "alpha-2" code format \[ISO3166\]; e.g., the United States and Sweden are
> "US" and "SE", respectively.
>
> [RFC 7643 section 4.1.2, lines 1321-1323](https://www.rfc-editor.org/rfc/rfc7643.txt)

> x509Certificates A list of certificates associated with the resource (e.g., a
> User). Each value contains exactly one DER-encoded X.509 certificate (see
> Section 4 of \[RFC5280\]), which MUST be base64 encoded per Section 4 of
> \[RFC4648\]. A single value MUST NOT contain multiple certificates and so does
> not contain the encoding "SEQUENCE OF Certificate" in any guise.
>
> [RFC 7643 section 4.1.2, lines 1375-1381](https://www.rfc-editor.org/rfc/rfc7643.txt)

> members A list of members of the Group. While values MAY be added or removed,
> sub-attributes of members are "immutable". The "value" sub-attribute contains
> the value of an "id" attribute of a SCIM resource, and the "$ref" sub-attribute
> must be the URI of a SCIM resource such as a "User", or a "Group".
>
> [RFC 7643 section 4.2, lines 1416-1421](https://www.rfc-editor.org/rfc/rfc7643.txt)

<details>
<summary>2 checks of scim2/test-suite: FAIL in standard, extended and entra</summary>

- `RFC7643-2.1-L366`
- `RFC7643-2.1-L369`

</details>

- Reported to the tester: <https://github.com/scim2/test-suite/issues/2>
- Decision: [D-023](../decisions/D-023-validate-references-lists-and-language-values-by-their-own-rules.md)
- [scim2/test-suite spec/run.go](https://github.com/scim2/test-suite/blob/3d80a46970a02ce114efeeb38f3f112b5d736d16/spec/run.go), retrieved 2026-12-22
- [scim2/test-suite fuzz/generate.go](https://github.com/scim2/test-suite/blob/3d80a46970a02ce114efeeb38f3f112b5d736d16/fuzz/generate.go), retrieved 2026-12-22

<a id="random-certificate-bytes"></a>

### Random bytes as an X.509 certificate

The check posts 33 random bytes in Base64 as x509Certificates.value, the only
binary attribute of the core schema. The RFC defines that value as exactly one
DER-encoded X.509 certificate, so the provider rejects it with 400 invalidValue.
A real certificate passes.

**Measured:** The check passes when a copy of the tester sends a real
certificate and an intermediary forwards its filter as a POST search.

> x509Certificates A list of certificates associated with the resource (e.g., a
> User). Each value contains exactly one DER-encoded X.509 certificate (see
> Section 4 of \[RFC5280\]), which MUST be base64 encoded per Section 4 of
> \[RFC4648\]. A single value MUST NOT contain multiple certificates and so does
> not contain the encoding "SEQUENCE OF Certificate" in any guise.
>
> [RFC 7643 section 4.1.2, lines 1375-1381](https://www.rfc-editor.org/rfc/rfc7643.txt)

> Arbitrary binary data. The attribute value MUST be base64 encoded as specified
> in Section 4 of \[RFC4648\].
>
> [RFC 7643 section 2.3.6, lines 537-538](https://www.rfc-editor.org/rfc/rfc7643.txt)

<details>
<summary>1 check of scimsandbox/scim-validator: FAIL in standard, extended and entra</summary>

- `RFC7643-2.3.6-0cfc0f`

</details>

- Decision: [D-022](../decisions/D-022-resolve-conflicting-characteristics-of-the-core-schemas.md)
- [scim-validator Rfc7643AttributeModelSpec](https://github.com/scimsandbox/scim-validator/blob/0f626c5a42d8b32ab0e063930248e0973050b38e/src/main/groovy/de/palsoftware/scim/validator/specs/Rfc7643AttributeModelSpec.groovy), retrieved 2026-12-22

## Expectations the RFC does not state

The tester expects behavior the RFC does not require or that contradicts it.

<a id="personal-data-in-get-filter"></a>

### Filter on personal data in a GET request

The check filters by GET on personal data (a userName containing '@', name,
emails or another personal attribute). The provider answers HTTP 403 scimType
sensitive, as RFC 7644 section 7.5.2 asks with SHOULD, and accepts the same
filter in a POST /.search body. The validator only admits 200 or 400 and never
retries by POST, so the behavior the check names is not reached.

**Measured:** All 15 checks pass with the unchanged tester when an intermediary
forwards the same filter as a POST search.

> Servers that receive HTTP GET requests using filters that contain sensitive or
> confidential personal information SHOULD respond with HTTP status code 403 to
> indicate that the operation is forbidden. A "scimType" error code of "sensitive"
> may be returned to indicate that the request must be submitted using POST.
>
> [RFC 7644 section 7.5.2, lines 4444-4448](https://www.rfc-editor.org/rfc/rfc7644.txt)

<details>
<summary>13 checks of scimsandbox/scim-validator: FAIL in standard and extended</summary>

- `RFC7643-3.1-73e95d`
- `RFC7643-7-139750`
- `RFC7643-7-4bbb58`
- `RFC7643-7-60f07b`
- `RFC7643-7-a1395e`
- `RFC7644-1.2-258cd0`
- `RFC7644-3.10-8d8c10`
- `RFC7644-3.2-bc7273`
- `RFC7644-3.4.2.2-862c56`
- `RFC7644-3.4.2.2-a8f5e2`
- `RFC7644-3.6-df3854`
- `RFC7644-3.9-0a40b1`
- `RFC7644-3.9-6f81ed`

</details>

<details>
<summary>2 checks of scimsandbox/scim-validator: FAIL in standard, extended and entra</summary>

- `RFC7644-3.10-imp-00cc4b`
- `RFC7644-3.4.2.2-f5314c`

</details>

- Decision: [D-061](../decisions/D-061-refuse-personal-data-in-get-filters.md)
- [scim-validator Rfc7644FilteringSpec](https://github.com/scimsandbox/scim-validator/blob/0f626c5a42d8b32ab0e063930248e0973050b38e/src/main/groovy/de/palsoftware/scim/validator/specs/Rfc7644FilteringSpec.groovy), retrieved 2026-12-22
- [scim-validator ScimBaseSpec (filter helpers)](https://github.com/scimsandbox/scim-validator/blob/0f626c5a42d8b32ab0e063930248e0973050b38e/src/main/groovy/de/palsoftware/scim/validator/base/ScimBaseSpec.groovy), retrieved 2026-12-22

<a id="events-in-completion"></a>

### Provisioning events in the completion token

The validator looks for provisioning events in the token retrieved from the
Location. That token is the completion (misc:asyncresp); RFC 9967 neither
requires nor forbids provisioning events in it, its examples carry only
asyncresp, and several SETs may share one txn. The provider publishes
provisioning events through the event feed.

**Measured:** Own requests: the receiver gets the provisioning events through
the event feed, and the create notice names id among its attributes.

> ... distinct state change or transaction within a SCIM service provider MAY
> result in multiple SETs issued each with distinct "jit" values and a common
> "txn" value. "txn" is REQUIRED to support asynchronous SCIM requests, CP, and
> replication to disambiguate or detect duplicate SETs regarding the same
> underlying transaction.
>
> [RFC 9967 section 2.2, lines 338-343](https://www.rfc-editor.org/rfc/rfc9967.txt)

> The Asynchronous Response Event signals the completion of a SCIM request. The
> event payload contains the attributes defined in Section 3.7 of \[RFC7644\] and
> is the same as a single SCIM Bulk Response Operation as per Section 3.7.3 of
> \[RFC7644\]. In the event, the "txn" claim MUST be set to the value originally
> returned to the requesting SCIM client (see Section 2.5.1.1).
>
> [RFC 9967 section 2.5.1.3, lines 816-821](https://www.rfc-editor.org/rfc/rfc9967.txt)

<details>
<summary>7 checks of scimsandbox/scim-validator: SKIP in extended</summary>

- `RFC9967-2.2-3f67c6`
- `RFC9967-2.2-c17805`
- `RFC9967-2.4-0234bf`
- `RFC9967-2.4-71c037`
- `RFC9967-2.4-a7de3a`
- `RFC9967-2.4.1-508a2d`
- `RFC9967-2.4.4-e89e1d`

</details>

- Decision: [D-018](../decisions/D-018-answer-asynchronous-bulk-requests-with-a-result-directory.md)
- [scim-validator Rfc9967EventsSpec](https://github.com/scimsandbox/scim-validator/blob/0f626c5a42d8b32ab0e063930248e0973050b38e/src/main/groovy/de/palsoftware/scim/validator/specs/Rfc9967EventsSpec.groovy), retrieved 2026-12-22
- [scim-validator Rfc9967BaseSpec](https://github.com/scimsandbox/scim-validator/blob/0f626c5a42d8b32ab0e063930248e0973050b38e/src/main/groovy/de/palsoftware/scim/validator/base/Rfc9967BaseSpec.groovy), retrieved 2026-12-22
- [draft-ietf-scim-events issue 7, completion retrieval URL](https://github.com/ietf-scim-wg/draft-ietf-scim-events/issues/7), retrieved 2026-12-22
- [draft-ietf-scim-events issue 15, several SETs with one txn](https://github.com/ietf-scim-wg/draft-ietf-scim-events/issues/15), retrieved 2026-12-22
- [SCIM WG mailing list, 'Possibility of Async bulk requests'](https://mailarchive.ietf.org/arch/msg/scim/vCKcKFInw7qvk0a2j1cUG2xp-F0/), retrieved 2026-12-22
- [i2scim, implementation by the RFC author](https://github.com/i2-open/i2scim), retrieved 2026-12-22
- [HarryKodden/scim, implementation](https://github.com/HarryKodden/scim), retrieved 2026-12-22

<a id="bulk-operation-url"></a>

### URL of each operation in an asynchronous Bulk request

The validator expects the Location of an asynchronous Bulk response to end with
the txn value. It builds the URL of each operation as Location + ':' + index.
RFC 9967 defines the txn of each operation (txn:index) but no URL per operation.
The Location only has to be a URI where the completion token MAY be retrieved.
The provider's Location is the completion of operation 0
(/AsyncResults/{txn}/0). A Link header (rel=linkset) names the directory that
links the completion of every operation.

**Measured:** Own request: every operation of an asynchronous Bulk request gets
exactly one completion event. Its txn is the Set-Txn value with the index of the
operation, and the events follow the order of the request.

> The "Location" header value MUST be one of the following: (a) a URI where the
> completion SCIM Event Token MAY be retrieved using HTTP GET or (b) the normal
> SCIM location header response specified by \[RFC7644\].
>
> [RFC 9967 section 2.5.1.1, lines 741-744](https://www.rfc-editor.org/rfc/rfc9967.txt)

> The "txn" claim MUST be set to the value originally returned to the requesting
> SCIM client (see Section 2.5.1.1) appended with a colon ":" and the zero-based
> array index of the operation expressed in the "Operations" attribute of the
> original bulk request. The "bulkId" parameter MUST NOT be used for this purpose
> as it is a temporary identifier and is not required for every operation.
>
> [RFC 9967 section 2.5.1.2, lines 793-798](https://www.rfc-editor.org/rfc/rfc9967.txt)

<details>
<summary>5 checks of scimsandbox/scim-validator: SKIP in extended</summary>

- `RFC9967-2.5.1.2-03f6b4`
- `RFC9967-2.5.1.2-74841e`
- `RFC9967-2.5.1.2-91c988`
- `RFC9967-2.5.1.2-d52ade`
- `RFC9967-2.5.1.2-d68c76`

</details>

- Decision: [D-018](../decisions/D-018-answer-asynchronous-bulk-requests-with-a-result-directory.md)
- [scim-validator Rfc9967AsyncSpec](https://github.com/scimsandbox/scim-validator/blob/0f626c5a42d8b32ab0e063930248e0973050b38e/src/main/groovy/de/palsoftware/scim/validator/specs/Rfc9967AsyncSpec.groovy), retrieved 2026-12-22
- [scim-validator Rfc9967BaseSpec](https://github.com/scimsandbox/scim-validator/blob/0f626c5a42d8b32ab0e063930248e0973050b38e/src/main/groovy/de/palsoftware/scim/validator/base/Rfc9967BaseSpec.groovy), retrieved 2026-12-22
- [draft-ietf-scim-events issue 7, completion retrieval URL](https://github.com/ietf-scim-wg/draft-ietf-scim-events/issues/7), retrieved 2026-12-22
- [draft-ietf-scim-events issue 15, several SETs with one txn](https://github.com/ietf-scim-wg/draft-ietf-scim-events/issues/15), retrieved 2026-12-22
- [SCIM WG mailing list, 'Possibility of Async bulk requests'](https://mailarchive.ietf.org/arch/msg/scim/vCKcKFInw7qvk0a2j1cUG2xp-F0/), retrieved 2026-12-22
- [i2scim, implementation by the RFC author](https://github.com/i2-open/i2scim), retrieved 2026-12-22
- [HarryKodden/scim, implementation](https://github.com/HarryKodden/scim), retrieved 2026-12-22

<a id="group-without-required-extension"></a>

### Group created without its required extension

The extended profile declares Group with a required schema extension. The
suite's CreateGroup posts only the core schema, so the provider rejects the
setup with 400. The fuzzed requests honor required extensions, but this helper
does not.

**Measured:** All 5 checks pass with the unchanged tester in the standard
profile, one of them with the corrected URL of the absolute member reference.

> required A Boolean value that specifies whether or not the schema extension is
> required for the resource type. If true, a resource of this type MUST include
> this schema extension and also include any attributes declared as required in
> this schema extension. If false, a resource of this type MAY omit this schema
> extension. REQUIRED.
>
> [RFC 7643 section 6, lines 1653-1658](https://www.rfc-editor.org/rfc/rfc7643.txt)

<details>
<summary>5 checks of scim2/test-suite: FAIL in extended</summary>

- `RFC7643-2.3.7-L555`
- `RFC7643-2.3.7-L577`
- `RFC7643-2.3.7-L578`
- `RFC7643-4.1.2-L1351`
- `RFC7643-4.1.2-L1354`

</details>

- Reported to the tester: <https://github.com/scim2/test-suite/issues/2>
- [scim2/test-suite spec/run.go](https://github.com/scim2/test-suite/blob/3d80a46970a02ce114efeeb38f3f112b5d736d16/spec/run.go), retrieved 2026-12-22

<a id="password-in-get-filter"></a>

### Password comparison in a GET request

The check sends a password comparison in a GET query string. A password is
confidential, so the provider answers HTTP 403 scimType sensitive (RFC 7644
section 7.5.2). It supports no password comparison, which RFC 7643 makes a MAY.
The same filter in a POST search body returns HTTP 400 invalidFilter (RFC 7644
table 9).

**Measured:** Own requests: the filter returns 403 sensitive by GET and 400
invalidFilter in a POST search body. The checks themselves do not pass.

> Testing for an equality match MAY be supported if there is an existing stored
> hashed value.
>
> [RFC 7643 section 4.1.1, lines 1211-1212](https://www.rfc-editor.org/rfc/rfc7643.txt)

> never The attribute is never returned. This may occur because the original
> attribute value (e.g., a hashed value) is not retained by the service provider.
> A service provider MAY allow attributes to be used in a search filter.
>
> [RFC 7643 section 7, lines 1782-1785](https://www.rfc-editor.org/rfc/rfc7643.txt)

> Servers that receive HTTP GET requests using filters that contain sensitive or
> confidential personal information SHOULD respond with HTTP status code 403 to
> indicate that the operation is forbidden. A "scimType" error code of "sensitive"
> may be returned to indicate that the request must be submitted using POST.
>
> [RFC 7644 section 7.5.2, lines 4444-4448](https://www.rfc-editor.org/rfc/rfc7644.txt)

<details>
<summary>2 checks of scimsandbox/scim-validator: FAIL in standard, extended and entra</summary>

- `RFC7643-4.1.1-e0aeef`
- `RFC7643-7-3a0cc1`

</details>

- Decision: [D-032](../decisions/D-032-gate-password-equality-searches-by-grant-and-candidate-budgets.md)
- [scim-validator Rfc7643SchemaDefinitionSpec](https://github.com/scimsandbox/scim-validator/blob/0f626c5a42d8b32ab0e063930248e0973050b38e/src/main/groovy/de/palsoftware/scim/validator/specs/Rfc7643SchemaDefinitionSpec.groovy), retrieved 2026-12-22
- [scim-validator Rfc7643UserGroupSchemasSpec](https://github.com/scimsandbox/scim-validator/blob/0f626c5a42d8b32ab0e063930248e0973050b38e/src/main/groovy/de/palsoftware/scim/validator/specs/Rfc7643UserGroupSchemasSpec.groovy), retrieved 2026-12-22

<a id="email-type-not-invented"></a>

### Email type that the client did not send

The check requires a non-blank email type although the client sent none. The RFC
names returning a type only as an example and qualifies it with 'when
appropriate'. The provider has no source to choose home or work and does not
invent one. Canonical spelling of sent type values is implemented.

**Measured:** Own request with two addresses: the type WORK is returned as work,
and the address without a type is returned without one. The check itself does
not pass.

> When returning multi-valued attributes, service providers SHOULD canonicalize
> the value returned (e.g., by returning a value for the sub-attribute "type",
> such as "home" or "work") when appropriate (e.g., for email addresses and URLs).
>
> [RFC 7643 section 2.4, lines 655-658](https://www.rfc-editor.org/rfc/rfc7643.txt)

<details>
<summary>1 check of scimsandbox/scim-validator: FAIL in standard, extended and entra</summary>

- `RFC7643-2.4-994c5d`

</details>

- Decision: [D-023](../decisions/D-023-validate-references-lists-and-language-values-by-their-own-rules.md)
- [scim-validator Rfc7643AttributeModelSpec](https://github.com/scimsandbox/scim-validator/blob/0f626c5a42d8b32ab0e063930248e0973050b38e/src/main/groovy/de/palsoftware/scim/validator/specs/Rfc7643AttributeModelSpec.groovy), retrieved 2026-12-22

<a id="filter-on-discovery"></a>

### Filter on a discovery endpoint

The request carries filter=invalid. The same paragraph that makes query
parameters ignored asks for HTTP 403 when a filter is provided; the suite tests
only the first sentence.

**Measured:** Own request with the same parameters: the answer is 403, as the
RFC asks.

> Figure 9 below. Query parameters described in Section 3.4.2, such as filtering,
> sorting, and pagination, SHALL be ignored. If a "filter" is provided, the
> service provider SHOULD respond with HTTP status code 403 (Forbidden) to ensure
> that clients cannot incorrectly assume that any matching conditions specified in
> a filter are true.
>
> [RFC 7644 section 4, lines 4124-4128](https://www.rfc-editor.org/rfc/rfc7644.txt)

<details>
<summary>1 check of scim2/test-suite: FAIL in standard, extended and entra</summary>

- `RFC7644-4-L4125`

</details>

- Reported to the tester: <https://github.com/scim2/test-suite/issues/2>
- Decision: [D-021](../decisions/D-021-answer-unsupported-methods-paths-and-capabilities-with-scim-errors.md)
- [scim2/test-suite spec/rfc7644\_4.go](https://github.com/scim2/test-suite/blob/3d80a46970a02ce114efeeb38f3f112b5d736d16/spec/rfc7644_4.go), retrieved 2026-12-22

<a id="pagination-members"></a>

### Pagination method inferred from the members of a page

The check infers the pagination method from the members of the page and wants
either nextCursor or startIndex. The default method is cursor (published as
defaultPaginationMethod), so the partial page carries nextCursor as RFC 9865
requires. It also carries startIndex, because RFC 7644 makes it REQUIRED on
every partial result and RFC 9865 does not lift that.

**Measured:** Own request: a partial page carries nextCursor and startIndex
together. The check itself does not pass.

> When a service provider supports both index-based and cursor-based pagination,
> clients can use the 'startIndex' or 'cursor' query parameters to request a
> specific method. Additionally, service providers supporting both pagination
> methods MUST choose a default pagination method to use when responding to
> requests that have not specified a pagination query parameter.
>
> [RFC 9865 section 2.4, lines 315-320](https://www.rfc-editor.org/rfc/rfc9865.txt)

> nextCursor A cursor value string that MAY be used in a subsequent request to
> obtain the next page of results. Service providers supporting cursor- based
> pagination MUST include nextCursor in all paged query responses except when
> returning the last page. nextCursor MUST be omitted from a response only to
> indicate that there are no more result pages.
>
> [RFC 9865 section 2, lines 158-165](https://www.rfc-editor.org/rfc/rfc9865.txt)

> startIndex The 1-based index of the first result in the current set of list
> results. REQUIRED when partial results are returned due to pagination.
>
> [RFC 7644 section 3.4.2, lines 832-834](https://www.rfc-editor.org/rfc/rfc7644.txt)

<details>
<summary>1 check of scimsandbox/scim-validator: FAIL in standard, extended and entra</summary>

- `RFC9865-2.4-65723e`

</details>

- Decision: [D-036](../decisions/D-036-define-cursor-pagination-rules-left-open-by-rfc-9865.md)
- [scim-validator Rfc9865CursorPaginationSpec](https://github.com/scimsandbox/scim-validator/blob/0f626c5a42d8b32ab0e063930248e0973050b38e/src/main/groovy/de/palsoftware/scim/validator/specs/Rfc9865CursorPaginationSpec.groovy), retrieved 2026-12-22

<a id="phone-number-canonicalized"></a>

### Phone number returned in its canonical form

The PATCH replace succeeds and adds the phone number; the check then looks for
the value exactly as sent. The provider canonicalizes an unambiguous
international number to its RFC 3966 tel URI (for example +155773379405 to
tel:+155773379405), which RFC 7643 asks for with SHOULD.

**Measured:** The check passes when a copy of the tester sends the number as a
tel URI. An intermediary forwards its filter as a POST search.

> phoneNumbers Phone numbers for the user. The value SHOULD be specified according
> to the format defined in \[RFC3966\], e.g., 'tel:+1-201-555-0123'. Service
> providers SHOULD canonicalize the value according to \[RFC3966\] format, when
> appropriate. The "display" sub-attribute MAY be used to return the canonicalized
> representation of the phone number value.
>
> [RFC 7643 section 4.1.2, lines 1255-1261](https://www.rfc-editor.org/rfc/rfc7643.txt)

<details>
<summary>1 check of scimsandbox/scim-validator: FAIL in standard and extended</summary>

- `RFC7644-3.5.2.3-8226cc`

</details>

- Decision: [D-023](../decisions/D-023-validate-references-lists-and-language-values-by-their-own-rules.md)
- [scim-validator Rfc7644PatchSpec](https://github.com/scimsandbox/scim-validator/blob/0f626c5a42d8b32ab0e063930248e0973050b38e/src/main/groovy/de/palsoftware/scim/validator/specs/Rfc7644PatchSpec.groovy), retrieved 2026-12-22

<a id="weak-tag-in-meta-version"></a>

### Weak entity tag demanded in meta.version

The suite demands W/ on every version. The RFC asks for W/ only when the entity
tag is not a strong validator. The provider's tag is a strong validator of the
authorized representation and equals the ETag header.

**Measured:** Own request: the version equals the ETag header and is a strong
tag. The check itself does not pass.

> If a service provider provides "version" (entity-tag) for a representation and
> the generation of that entity-tag does not satisfy all of the characteristics of
> a strong validator (see Section 2.1 of \[RFC7232\]), then the origin server MUST
> mark the "version" (entity-tag) as weak by prefixing its opaque value with "W/"
> (case sensitive).
>
> [RFC 7643 section 3.1, lines 936-942](https://www.rfc-editor.org/rfc/rfc7643.txt)

> The SCIM protocol supports resource versioning via standard HTTP ETags (Section
> 2.3 of \[RFC7232\]). Service providers MAY support weak ETags as the preferred
> mechanism for performing conditional retrievals and ensuring that clients do not
> inadvertently overwrite each other's changes, respectively. When supported, SCIM
> ETags MUST be specified as an HTTP header and SHOULD be specified within the
> 'version' attribute contained in the resource's 'meta' attribute.
>
> [RFC 7644 section 3.14, lines 3963-3969](https://www.rfc-editor.org/rfc/rfc7644.txt)

<details>
<summary>1 check of scim2/test-suite: FAIL in standard, extended and entra</summary>

- `RFC7643-3.1-L940`

</details>

- Reported to the tester: <https://github.com/scim2/test-suite/issues/2>
- Decision: [D-009](../decisions/D-009-version-each-authorized-representation.md)
- [scim2/test-suite spec/rfc7643\_3\_1.go](https://github.com/scim2/test-suite/blob/3d80a46970a02ce114efeeb38f3f112b5d736d16/spec/rfc7643_3_1.go), retrieved 2026-12-22

## Limits of a tester

The tester cannot reach a feature the host offers.

<a id="immutable-attribute"></a>

### Immutable attribute on User or Group

The checks need a single-valued immutable attribute on User or Group. The core
schemas define none; the mounted TestResource type has one (immutableAttr), but
the validator does not look there.

**Measured:** All 4 checks pass when a copy of the tester uses the attribute of
the TestResource type. An intermediary forwards its filter as a POST search.

> immutable The attribute MAY be defined at resource creation (e.g., POST) or at
> record replacement via a request (e.g., a PUT). The attribute SHALL NOT be
> updated.
>
> [RFC 7643 section 7, lines 1764-1766](https://www.rfc-editor.org/rfc/rfc7643.txt)

<details>
<summary>4 checks of scimsandbox/scim-validator: SKIP in standard, extended and entra</summary>

- `RFC7643-7-031493`
- `RFC7644-3.5.1-019f75`
- `RFC7644-3.5.1-2e5206`
- `RFC7644-3.5.2-0cc87d`

</details>

- [scim-validator Rfc7643SchemaDefinitionSpec](https://github.com/scimsandbox/scim-validator/blob/0f626c5a42d8b32ab0e063930248e0973050b38e/src/main/groovy/de/palsoftware/scim/validator/specs/Rfc7643SchemaDefinitionSpec.groovy), retrieved 2026-12-22
- [scim-validator Rfc7644PatchSpec](https://github.com/scimsandbox/scim-validator/blob/0f626c5a42d8b32ab0e063930248e0973050b38e/src/main/groovy/de/palsoftware/scim/validator/specs/Rfc7644PatchSpec.groovy), retrieved 2026-12-22
- [scim-validator Rfc7644ResourcesSpec](https://github.com/scimsandbox/scim-validator/blob/0f626c5a42d8b32ab0e063930248e0973050b38e/src/main/groovy/de/palsoftware/scim/validator/specs/Rfc7644ResourcesSpec.groovy), retrieved 2026-12-22

<a id="request-returned-attribute"></a>

### Attribute returned only on request

The check looks for a writable returned='request' attribute on User or Group
only. The core schemas define none; the mounted TestResource type has one
(requestOnlyAttr), but the validator does not look there.

**Measured:** The check passes when a copy of the tester uses the attribute of
the TestResource type. An intermediary forwards its filter as a POST search.

> request The attribute is returned in response to any PUT, POST, or PATCH
> operations if the attribute was specified by the client (for example, the
> attribute was modified). The attribute is returned in a SCIM query operation
> only if specified in the "attributes" parameter.
>
> [RFC 7643 section 7, lines 1805-1809](https://www.rfc-editor.org/rfc/rfc7643.txt)

<details>
<summary>1 check of scimsandbox/scim-validator: SKIP in standard, extended and entra</summary>

- `RFC7643-7-imp-9a1eb1`

</details>

- [scim-validator Rfc7643SchemaCharacteristicsImplicitSpec](https://github.com/scimsandbox/scim-validator/blob/0f626c5a42d8b32ab0e063930248e0973050b38e/src/main/groovy/de/palsoftware/scim/validator/specs/Rfc7643SchemaCharacteristicsImplicitSpec.groovy), retrieved 2026-12-22

<a id="security-events-attribute-unknown"></a>

### Discovery attribute of RFC 9967 unknown to the client library

The extended profile publishes the RFC 9967 attribute securityEvents in
/ServiceProviderConfig. The ServiceProviderConfig model of scim2-models forbids
attributes it does not declare.

**Measured:** The check passes with the unchanged tester in the standard
profile, whose document has no securityEvents.

> securityEvents: A SCIM complex attribute that specifies the available
> capabilities related to asynchronous Security Events based on \[RFC8417\]. This
> attribute is OPTIONAL, and when absent, it indicates the SCIM service provider
> does not support or is not currently configured for Security Events.
>
> [RFC 9967 section 4, lines 1012-1017](https://www.rfc-editor.org/rfc/rfc9967.txt)

<details>
<summary>1 check of scim2-tester via scim2-cli: FAIL in extended</summary>

- `service_provider_config_endpoint`

</details>

- Reported to the tester: <https://github.com/python-scim/scim2-models/issues/214>
- Decision: [D-018](../decisions/D-018-answer-asynchronous-bulk-requests-with-a-result-directory.md)
- [scim2-models resources/service\_provider\_config.py](https://github.com/python-scim/scim2-models/blob/0.12.7/scim2_models/resources/service_provider_config.py), retrieved 2026-12-22

## Optional features not in use

The check needs an optional (MAY or OPTIONAL) feature this profile does not use.

<a id="no-async-or-events"></a>

### No asynchronous requests or security events in the standard profile

The standard profile offers no asynchronous requests and no security events. Its
ServiceProviderConfig has no securityEvents, which RFC 9967 defines as OPTIONAL
and as 'not supported' when absent. The extended profile offers both and runs
these checks.

**Measured:** 25 of the 37 checks pass with the unchanged tester in the extended
profile. It skips the other 12 there as well. Own requests show the behavior
they ask for. The entries for the operation URLs of a Bulk response and for the
events in the completion token describe it.

> securityEvents: A SCIM complex attribute that specifies the available
> capabilities related to asynchronous Security Events based on \[RFC8417\]. This
> attribute is OPTIONAL, and when absent, it indicates the SCIM service provider
> does not support or is not currently configured for Security Events.
>
> [RFC 9967 section 4, lines 1012-1017](https://www.rfc-editor.org/rfc/rfc9967.txt)

> In response, the SCIM service provider returns either a normal SCIM response or
> HTTP status code 202 (Accepted).
>
> [RFC 9967 section 2.5.1.1, lines 735-736](https://www.rfc-editor.org/rfc/rfc9967.txt)

<details>
<summary>37 checks of scimsandbox/scim-validator: SKIP in standard and entra</summary>

- `RFC9967-2.1-085965`
- `RFC9967-2.1-097f43`
- `RFC9967-2.1-6289f0`
- `RFC9967-2.1-65b4a2`
- `RFC9967-2.1-91f518`
- `RFC9967-2.1-c2f0f5`
- `RFC9967-2.1-c78147`
- `RFC9967-2.1-d80019`
- `RFC9967-2.1-f33921`
- `RFC9967-2.2-3f67c6`
- `RFC9967-2.2-9cfe0b`
- `RFC9967-2.2-c17805`
- `RFC9967-2.4-0234bf`
- `RFC9967-2.4-71c037`
- `RFC9967-2.4-a7de3a`
- `RFC9967-2.4.1-508a2d`
- `RFC9967-2.4.1-cca8a1`
- `RFC9967-2.4.4-e89e1d`
- `RFC9967-2.4.4-f76b8b`
- `RFC9967-2.5.1.1-27ac2b`
- `RFC9967-2.5.1.1-4a2b7e`
- `RFC9967-2.5.1.1-505e1c`
- `RFC9967-2.5.1.1-7f39f7`
- `RFC9967-2.5.1.1-84d853`
- `RFC9967-2.5.1.1-d6dbf7`
- `RFC9967-2.5.1.1-eca9d9`
- `RFC9967-2.5.1.2-03f6b4`
- `RFC9967-2.5.1.2-74841e`
- `RFC9967-2.5.1.2-91c988`
- `RFC9967-2.5.1.2-d52ade`
- `RFC9967-2.5.1.2-d68c76`
- `RFC9967-2.5.1.3-3f18cc`
- `RFC9967-2.5.1.3-8817f0`
- `RFC9967-3-236722`
- `RFC9967-4-85b9e0`
- `RFC9967-5-8f317e`
- `RFC9967-5-e3dca4`

</details>

- Decision: [D-018](../decisions/D-018-answer-asynchronous-bulk-requests-with-a-result-directory.md)
- [scim-validator Rfc9967AsyncSpec](https://github.com/scimsandbox/scim-validator/blob/0f626c5a42d8b32ab0e063930248e0973050b38e/src/main/groovy/de/palsoftware/scim/validator/specs/Rfc9967AsyncSpec.groovy), retrieved 2026-12-22
- [scim-validator Rfc9967EventsSpec](https://github.com/scimsandbox/scim-validator/blob/0f626c5a42d8b32ab0e063930248e0973050b38e/src/main/groovy/de/palsoftware/scim/validator/specs/Rfc9967EventsSpec.groovy), retrieved 2026-12-22

<a id="default-active-value"></a>

### Default value for active

The check needs a defaulted 'active'. Assigning default values to attributes the
client did not assert is a MAY, and the provider assigns none.

**Measured:** Own requests: a user created without active has no active value,
and a filter on active finds the users that have the value. The condition of the
check is not met.

> o Attributes whose mutability is "readWrite" (see Section 2.2 of \[RFC7643\])
> and that are omitted from the request body MAY be assumed to be not asserted by
> the client. The service provider MAY assign a default value to non-asserted
> attributes in the final resource representation.
>
> [RFC 7644 section 3.3, lines 586-590](https://www.rfc-editor.org/rfc/rfc7644.txt)

> When applying a comparison (e.g., "eq") or presence filter (e.g., "pr") to a
> defaulted attribute, the service provider SHALL use the value that was returned
> to the client that last created or modified the attribute.
>
> [RFC 7644 section 3.4.2.2, lines 1202-1205](https://www.rfc-editor.org/rfc/rfc7644.txt)

<details>
<summary>1 check of scimsandbox/scim-validator: SKIP in standard, extended and entra</summary>

- `RFC7644-3.4.2.2-a1f250`

</details>

- [scim-validator Rfc7644FilteringSpec](https://github.com/scimsandbox/scim-validator/blob/0f626c5a42d8b32ab0e063930248e0973050b38e/src/main/groovy/de/palsoftware/scim/validator/specs/Rfc7644FilteringSpec.groovy), retrieved 2026-12-22

<a id="member-display-label"></a>

### Display label of a group member

The check needs a provider-derived display label for Group members. The RFC 7643
Group schema defines members with value, $ref and type; the provider returns a
display only when the client sent one.

**Measured:** Own request: the provider returns a display label for a member
only when the client sent one. The condition of the check is therefore not met.

> "bjensen"). The value provided SHOULD be the primary textual label by which this
> User is normally displayed by the service provider when presenting it to
> end-users.
>
> [RFC 7643 section 4.1.1, lines 1085-1087](https://www.rfc-editor.org/rfc/rfc7643.txt)

> members A list of members of the Group. While values MAY be added or removed,
> sub-attributes of members are "immutable". The "value" sub-attribute contains
> the value of an "id" attribute of a SCIM resource, and the "$ref" sub-attribute
> must be the URI of a SCIM resource such as a "User", or a "Group".
>
> [RFC 7643 section 4.2, lines 1416-1421](https://www.rfc-editor.org/rfc/rfc7643.txt)

<details>
<summary>1 check of scimsandbox/scim-validator: SKIP in standard, extended and entra</summary>

- `RFC7643-4.1.1-ba674c`

</details>

- [scim-validator Rfc7643UserGroupSchemasSpec](https://github.com/scimsandbox/scim-validator/blob/0f626c5a42d8b32ab0e063930248e0973050b38e/src/main/groovy/de/palsoftware/scim/validator/specs/Rfc7643UserGroupSchemasSpec.groovy), retrieved 2026-12-22

<a id="nested-complex-attribute"></a>

### Complex object within a sub-attribute

The Schema resource MAY contain a complex object within a sub-attribute; the
published schemas need none.

**Measured:** Own request: none of the 7 published schemas has a complex
attribute within a sub-attribute, so the condition of the check is not met.

> Unlike other core resources, the "Schema" resource MAY contain a complex object
> within a sub-attribute, and all attributes are REQUIRED unless otherwise
> specified.
>
> [RFC 7643 section 7, lines 1676-1678](https://www.rfc-editor.org/rfc/rfc7643.txt)

<details>
<summary>1 check of scimsandbox/scim-validator: SKIP in standard, extended and entra</summary>

- `RFC7643-7-ccf43b`

</details>

- [scim-validator Rfc7643SchemaDefinitionSpec](https://github.com/scimsandbox/scim-validator/blob/0f626c5a42d8b32ab0e063930248e0973050b38e/src/main/groovy/de/palsoftware/scim/validator/specs/Rfc7643SchemaDefinitionSpec.groovy), retrieved 2026-12-22

<a id="no-required-extension"></a>

### No resource type with a required extension in the standard profile

The standard profile declares no resource type with a required schema extension;
the RFC rule applies only 'if true'. The extended profile mounts Group with a
required extension, where the check runs.

**Measured:** The check passes with the unchanged tester in the extended
profile.

> required A Boolean value that specifies whether or not the schema extension is
> required for the resource type. If true, a resource of this type MUST include
> this schema extension and also include any attributes declared as required in
> this schema extension. If false, a resource of this type MAY omit this schema
> extension. REQUIRED.
>
> [RFC 7643 section 6, lines 1653-1658](https://www.rfc-editor.org/rfc/rfc7643.txt)

<details>
<summary>1 check of scimsandbox/scim-validator: SKIP in standard and entra</summary>

- `RFC7643-6-88ed1f`

</details>

- [scim-validator Rfc7643ResourceTypeSpec](https://github.com/scimsandbox/scim-validator/blob/0f626c5a42d8b32ab0e063930248e0973050b38e/src/main/groovy/de/palsoftware/scim/validator/specs/Rfc7643ResourceTypeSpec.groovy), retrieved 2026-12-22

<a id="strong-entity-tag"></a>

### Strong entity tag where the check wants a weak one

Weak ETags are a MAY. The provider issues strong entity tags of the authorized
representation and compares If-Match strongly; the check fails on a strong ETag.

**Measured:** Own request: the response carries a strong ETag. The check itself
does not pass.

> The SCIM protocol supports resource versioning via standard HTTP ETags (Section
> 2.3 of \[RFC7232\]). Service providers MAY support weak ETags as the preferred
> mechanism for performing conditional retrievals and ensuring that clients do not
> inadvertently overwrite each other's changes, respectively. When supported, SCIM
> ETags MUST be specified as an HTTP header and SHOULD be specified within the
> 'version' attribute contained in the resource's 'meta' attribute.
>
> [RFC 7644 section 3.14, lines 3963-3969](https://www.rfc-editor.org/rfc/rfc7644.txt)

<details>
<summary>1 check of scimsandbox/scim-validator: FAIL in standard, extended and entra</summary>

- `RFC7644-3.14-d7fe9f`

</details>

- Decision: [D-009](../decisions/D-009-version-each-authorized-representation.md)
- [scim-validator Rfc7644VersioningSpec](https://github.com/scimsandbox/scim-validator/blob/0f626c5a42d8b32ab0e063930248e0973050b38e/src/main/groovy/de/palsoftware/scim/validator/specs/Rfc7644VersioningSpec.groovy), retrieved 2026-12-22

## Decisions of Doka.Scim

The RFC leaves the behavior open and a decision record chooses it.

<a id="bare-extension-path"></a>

### Extension URN alone as a PATCH path

The PATCH path is a bare extension schema URN. The PATCH path grammar is
attrPath / valuePath with attrPath = \[URI ":"\] ATTRNAME, so a URN without an
attribute name is no path. The provider answers 400 invalidPath and accepts the
same change path-less or per attribute.

**Measured:** All 5 checks pass when a copy of the tester sends valid values and
an intermediary sends the same change without a path. The run uses the variant
of the host. With the bare URN as path the answer stays 400 invalidPath.

> The "path" attribute value is a String containing an attribute path describing
> the target of the operation. The "path" attribute is OPTIONAL for "add" and
> "replace" and is REQUIRED for "remove" operations. See relevant operation
> sections below for details. The "path" attribute is described by the following
> ABNF syntax rule: PATH = attrPath / valuePath \[subAttr\]
>
> [RFC 7644 section 3.5.2, lines 1855-1862](https://www.rfc-editor.org/rfc/rfc7644.txt)

> attrPath = \[URI ":"\] ATTRNAME \*1subAttr
>
> [RFC 7644 section 3.4.2.2, lines 1150](https://www.rfc-editor.org/rfc/rfc7644.txt)

<details>
<summary>1 check of scim2-tester via scim2-cli: FAIL in extended</summary>

- `check_replace_attribute[Group][urn:example:scim:schemas:extension:conformance:2.0:Group]`

</details>

<details>
<summary>4 checks of scim2-tester via scim2-cli: FAIL in standard, extended and entra</summary>

- `check_add_attribute[User][urn:example:scim:schemas:extension:assignment:2.0:User]`
- `check_add_attribute[User][urn:ietf:params:scim:schemas:extension:enterprise:2.0:User]`
- `check_replace_attribute[User][urn:example:scim:schemas:extension:assignment:2.0:User]`
- `check_replace_attribute[User][urn:ietf:params:scim:schemas:extension:enterprise:2.0:User]`

</details>

- Reported to the tester: <https://github.com/python-scim/scim2-tester/issues/38#issuecomment-7934211626>
- Decision: [D-024](../decisions/D-024-treat-a-bare-extension-schema-urn-as-no-attribute.md)
- [scim2-tester checkers/patch\_add.py](https://github.com/python-scim/scim2-tester/blob/0.6.6/scim2_tester/checkers/patch_add.py), retrieved 2026-12-22
- [RFC 7644 erratum 7122 (held for document update; adds attrExp to PATH, no bare URN)](https://www.rfc-editor.org/errata/eid7122), retrieved 2026-12-22

<a id="entra-values-as-sent"></a>

### Contact value kept as sent under the Entra profile

The check expects a canonical email, phone or messaging value. RFC 7643 asks for
it with SHOULD. Microsoft asks providers not to transform data received from
Entra ID, so a channel with the Entra profile returns these values as sent.
Channels with the default profile canonicalize them.

**Measured:** The same checks pass in the standard profile, whose client uses
the default compatibility profile.

> emails Email addresses for the User. The value SHOULD be specified according to
> \[RFC5321\]. Service providers SHOULD canonicalize the value according to
> \[RFC5321\], e.g., "bjensen@example.com" instead of "bjensen@EXAMPLE.COM".
>
> [RFC 7643 section 4.1.2, lines 1243-1248](https://www.rfc-editor.org/rfc/rfc7643.txt)

<details>
<summary>3 checks of scimsandbox/scim-validator: FAIL in entra</summary>

- `RFC7643-4.1.2-4c3cb4`
- `RFC7643-4.1.2-b36a3c`
- `RFC7643-4.1.2-cc4d0a`

</details>

- Decision: [D-023](../decisions/D-023-validate-references-lists-and-language-values-by-their-own-rules.md)
- [scim-validator Rfc7643UserGroupSchemasSpec](https://github.com/scimsandbox/scim-validator/blob/0f626c5a42d8b32ab0e063930248e0973050b38e/src/main/groovy/de/palsoftware/scim/validator/specs/Rfc7643UserGroupSchemasSpec.groovy), retrieved 2026-12-24
- [Microsoft Learn, Tutorial: Develop a SCIM endpoint](https://learn.microsoft.com/en-us/entra/identity/app-provisioning/use-scim-to-provision-users-and-groups), retrieved 2026-12-24

<a id="entra-one-work-email"></a>

### Second work email address under the Entra profile

The check creates a user with two email addresses of the type work. An active
Entra binding allows one, because Entra addresses the value as emails\[type eq
"work"\].value, which would name both. The provider answers 400 invalidValue.
Channels without the binding accept the user.

**Measured:** The same checks pass in the standard profile, whose client uses
the default compatibility profile.

> invalidValue: A required value was missing, or the value specified was not
> compatible with the operation or attribute type (see Section 2.2 of
> \[RFC7643\]), or resource schema (see Section 4 of \[RFC7643\]).
>
> [RFC 7644 section 3.12, lines 3883-3890](https://www.rfc-editor.org/rfc/rfc7644.txt)

<details>
<summary>2 checks of scimsandbox/scim-validator: FAIL in entra</summary>

- `RFC7644-3.5.2.2-4e484f`
- `RFC7644-3.5.2.3-994959`

</details>

- Decision: [D-027](../decisions/D-027-limit-client-conventions-to-named-profiles-and-agreements.md)
- [scim-validator Rfc7644PatchSpec](https://github.com/scimsandbox/scim-validator/blob/0f626c5a42d8b32ab0e063930248e0973050b38e/src/main/groovy/de/palsoftware/scim/validator/specs/Rfc7644PatchSpec.groovy), retrieved 2026-12-24
- [Microsoft Learn, Tutorial: Develop a SCIM endpoint](https://learn.microsoft.com/en-us/entra/identity/app-provisioning/use-scim-to-provision-users-and-groups), retrieved 2026-12-24

<a id="bare-required-extension-path"></a>

### Removal of a required extension by its URN alone

The check removes the required Group extension by its bare schema URN and
expects scimType mutability. A bare URN is no PATCH path, so the provider
answers 400 invalidPath before mutability is evaluated.

**Measured:** The check passes when a copy of the tester sends valid values and
an intermediary sends the same change without a path. The run uses the variant
of the host. With the bare URN as path the answer stays 400 invalidPath.

> The "path" attribute value is a String containing an attribute path describing
> the target of the operation. The "path" attribute is OPTIONAL for "add" and
> "replace" and is REQUIRED for "remove" operations. See relevant operation
> sections below for details. The "path" attribute is described by the following
> ABNF syntax rule: PATH = attrPath / valuePath \[subAttr\]
>
> [RFC 7644 section 3.5.2, lines 1855-1862](https://www.rfc-editor.org/rfc/rfc7644.txt)

> attrPath = \[URI ":"\] ATTRNAME \*1subAttr
>
> [RFC 7644 section 3.4.2.2, lines 1150](https://www.rfc-editor.org/rfc/rfc7644.txt)

<details>
<summary>1 check of scim2-tester via scim2-cli: WARN in extended</summary>

- `check_remove_required_attribute[Group][urn:example:scim:schemas:extension:conformance:2.0:Group]`

</details>

- Reported to the tester: <https://github.com/python-scim/scim2-tester/issues/38#issuecomment-7934211626>
- Decision: [D-024](../decisions/D-024-treat-a-bare-extension-schema-urn-as-no-attribute.md)
- [scim2-tester checkers/patch\_remove.py](https://github.com/python-scim/scim2-tester/blob/0.6.6/scim2_tester/checkers/patch_remove.py), retrieved 2026-12-22
