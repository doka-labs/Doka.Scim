---
id: D-022
status: implemented
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Characteristics of core and enterprise schema attributes where RFC 7643 contradicts itself or leaves a gap"
supersedes: []
superseded-by: []
amends: []
amended-by: ["D-050"]
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-022 -- Resolve conflicting characteristics of the core schemas

## Context and Problem Statement

The provider publishes the User, Group, Enterprise User, ResourceType and
Schema definitions of RFC 7643 through discovery and validates every request
against them. In several places RFC 7643 contradicts itself or leaves a gap:

- Section 2.3.7 calls references case exact. The schema listing of section
  8.7 marks nine reference attributes `caseExact: false`; erratum 6001
  (held for document update) proposes true for three of them.
- The listing of section 8.7.2 marks the three URLs of the
  ServiceProviderConfig schema `caseExact: false`. No erratum covers them.
- Section 8.7.1 lists seven `display` sub-attributes of the User with
  `mutability: readWrite` and describes them as READ-ONLY; erratum 8358 (held
  for document update) proposes removing READ-ONLY.
- `Group.members.display` appears in the text but has no schema definition.
  Erratum 6011 (reported) proposes a `readOnly` string for it.
- Section 2.3.6 defines binary values as case exact, while the listing marks
  `x509Certificates.value` `caseExact: false`; erratum 6000 (reported)
  proposes true.
- Section 6 calls `schemaExtensions` optional with two required
  sub-attributes, and the listing in section 8.7.2 differs.
- Section 2.1 requires attribute names to start with ALPHA, while sections
  2.3.7 and 2.4 and the standard schemas use `$ref`. Erratum 8924 (held for
  document update) proposes a rule that allows a leading `$` in every name.
- Section 1.1 uses REQUIRED without saying whether support, a value or the
  characteristic `required` is meant. Errata 8280 and 8281 (held for document
  update) propose clearer definitions.
- Section 2.1 allows `$` inside an attribute name. The `nameChar` rule of the
  filter grammar in RFC 7644 section 3.4.2.2 does not contain `$`.

Which characteristics does the provider publish and enforce in these places?

## Decision Drivers

- Discovery, validation, filtering, PATCH and storage use one central
  definition of each attribute, so a published characteristic is the one the
  provider enforces.
- Where the RFC contradicts itself, one reading is chosen. It follows the
  general rule of the RFC and the direction of its errata, and claims no
  official correction.
- No reading invents data or widens what clients may send beyond what the
  standard schemas need.

## Considered Options

- Publish one consistent reading per gap, following the general rules and the
  errata direction
- Publish the printed schema listings of section 8.7 unchanged

## Decision Outcome

Chosen option: "Publish one consistent reading per gap, following the general
rules and the errata direction", because every published characteristic then
matches the general rule it derives from and what the provider enforces.

The provisions of this decision are:

- The nine reference attributes `User.profileUrl`, `User.photos.value`,
  `User.groups.$ref`, `Group.members.$ref`, `EnterpriseUser.manager.$ref`,
  `ServiceProviderConfig.documentationUri`, `authenticationSchemes.specUri`,
  `authenticationSchemes.documentationUri` and `ResourceType.endpoint` are
  `caseExact: true`. This does not make every URL byte-exact; the `$ref` rules
  of section 2.4, including RFC 3986 canonicalization, still apply.
- The three ServiceProviderConfig URLs can also be read as deliberate
  exceptions: the listing prints `caseExact: false` for each, and no erratum
  objects. This record does not choose that reading. Section 2.3.7 calls every
  reference case exact, and no text of section 5 or 8.7.2 names an exception.
- `emails.display`, `phoneNumbers.display`, `ims.display`, `photos.display`,
  `entitlements.display`, `roles.display` and `x509Certificates.display` are
  `readWrite`. `User.groups.display` is `readOnly`, as section 8.7.1 lists it.
  Other `display` sub-attributes keep the immutable default of section 2.4. The provider applies this default to a `display` of a host
  schema's multi-valued attribute that states no mutability. A stated
  mutability stays as given.
- `Group.members.display` is an optional single-valued string with
  `caseExact: false`, `mutability: immutable`, `returned: default` and
  `uniqueness: none`.
- `User.x509Certificates.value` is binary and `caseExact: true`. Each value is
  standard Base64 of exactly one complete DER X.509 certificate. Equality
  compares the decoded octets, so padding variants are the same value. Ordering
  operators return `invalidFilter`.
- `ResourceType.schemaExtensions` is an optional, multi-valued, read-only list
  returned by default. A present entry needs a `schema` URI that equals a
  Schema id and a real boolean `required`; `required: false` is a value, not
  an omission.
- Where RFC 7643 does not contradict itself, the provider publishes the
  characteristics of the section 8.7 listing, including its verified errata.
  Verified erratum 8475 makes `ResourceType.name` and
  `ResourceType.endpoint` `caseExact: true` and `uniqueness: server`. This
  agrees with section 3.1, which makes `meta.resourceType` case exact.
- The published User and Group schemas list the common attributes `id`,
  `externalId` and `meta`. RFC 7643 section 3.1 allows existing schema
  definitions to list them with MAY. They carry the characteristics of section
  3.1, which take precedence: `id` is `caseExact`, `readOnly`, returned `always`
  and server-unique; `externalId` is `caseExact` and `readWrite`; `meta` and its
  sub-attributes are `readOnly` and returned by default, with `resourceType` and
  `version` case exact. The section 8.7 listing, which omits them, does not
  contradict this. `id` and `meta` are listed for every caller who may read the
  schema, `externalId` only under its field grant.
- Schema descriptions under `/Schemas` carry every metadata member their
  context requires, including `required: false`, `mutability: readWrite`,
  `returned: default` and `uniqueness: none`.
- Ordinary attribute names follow section 2.1, including an inner `$` such as
  `a$b`. The standardized name `$ref` is accepted only where the registered
  schema defines it, and names compare case-insensitively. Erratum 8924 is a
  held proposal and does not widen this rule.
- Filter and PATCH paths accept the same names, including `$`. RFC 7643
  section 2.1 defines the names, and the filter grammar of RFC 7644 section
  3.4.2.2 omits `$`. This record chooses RFC 7643, so every valid name stays
  addressable.
- REQUIRED in an attribute description means here that the attribute has a
  value, as erratum 8280 proposes. The characteristic `required` names the
  attributes a PUT request must specify, as RFC 7644 section 3.5.1 and erratum
  8281 say. Both errata are held for document update. They support this reading
  and do not correct the RFC.
- Section 7 makes every attribute of a Schema resource REQUIRED unless
  otherwise specified, returns its `id` always and calls its `name`
  OPTIONAL. The section 8.7.2 listing prints `required: false` for
  `required`, `mutability` and `returned` of `attributes` and
  `subAttributes`, `required: true` for `name` and `returned: default` for
  `id`. The provider follows section 7: those three are required, `name` is
  optional and `id` is returned always. `caseExact` applies only to string
  attributes and `uniqueness` not to boolean, binary, dateTime or complex
  ones, so both stay optional as printed.

### Consequences

- Good, because a client that reads discovery learns exactly the rules the
  provider applies.
- Good, because references, certificates and display names behave as the
  general rules of RFC 7643 describe them.
- Bad, because discovery differs from the printed listings of section 8.7 in
  these attributes, and a client that compares against the listing sees a
  difference.
- Bad, because each reading resolves a contradiction of the published text,
  and the held or reported errata only show a direction. A later official
  correction could choose differently.

### Confirmation

Checks already performed by the test suites:

- `SchemaDiscoveryTests.CommonAttributes` lists `id`, `externalId` and
  `meta` in the User and Group schemas with the characteristics of section
  3.1.
- `SchemaDiscoveryTests.Representations` publishes the characteristics of
  every User attribute, including the User reference fields and the seven
  `display` sub-attributes.
- `ScimReplacementTests.Lists` keeps each member's `display` by member id and
  rejects a replacement that changes the immutable `display` of a continuing
  member.
- `ScimBinaryValueTests.Certificates` and `ScimFilterEvaluatorTests` accept an
  unpadded DER certificate, reject the URL alphabet and non-certificate values.
  They treat values with and without padding as equal. They refuse to release
  two concatenated certificates.
- `ScimDiscoverySchemasTests` checks that `schemaExtensions` is an optional
  list whose entries require both members.
- `ScimSchemaRegistryTests.Complex` gives a list's `display` without a
  mutability the value immutable and keeps a stated one.
  `ScimSchemaDocumentTests` publishes it.
- `ScimAttributeNameTests` rejects names outside the rule of section 2.1.
- The RFC conformance view in [docs/conformance](../conformance) lists the
  statements of RFC 7643 sections 2, 6, 7 and 8.7 with their tests. Whether
  each test proves its statement is reviewed as
  [D-059](D-059-count-a-statement-as-covered-only-when-a-test-proves-it.md)
  defines.
- `SchemaDiscoveryTests.ServiceRepresentations` publishes
  `ResourceType.endpoint` with `caseExact: true` and `uniqueness: server`,
  and `ResourceType.name` with `caseExact: true`.
- `ScimFilterParserTests` accepts a short filter path with an inner `$`, also
  as a sub-attribute, and rejects a name that starts with `$`.

## Pros and Cons of the Options

### Publish one consistent reading per gap, following the general rules and the errata direction

- Good, because the general rules and the published schema agree.
- Good, because each reading names its source and errata, so it can be
  revisited when an erratum is decided.
- Bad, because some published values differ from the printed listing.

### Publish the printed schema listings of section 8.7 unchanged

- Good, because discovery would match the RFC text literally.
- Bad, because the provider would publish characteristics that contradict the
  general rules it enforces. Examples are case-insensitive binary values or
  read-only `display` attributes that are `readWrite`.
- Bad, because `Group.members.display` would stay undefined although the text
  uses it.

## More Information

The case rules of `password` and the preparation of `userName` are recorded
with the password and user name decisions.

### Re-evaluation Triggers

- An erratum on these attributes is verified or rejected.
- A supported client depends on a printed characteristic this record
  replaces.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner as seven closed decisions
  of the project specification, one per gap, before implementation.
- 2026-12-16: Amended by D-050, which makes `Group.members.value` and
  `User.groups.value` case exact.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-20: The listing of section 8.7 has nine reference attributes with
  caseExact false, not eight; ResourceType.endpoint joins the reference rule.
- 2026-12-20: ResourceType.endpoint publishes the listed uniqueness none,
  because no passage of RFC 7643 supports another value. The code change is
  pending.
- 2026-12-20: The record names two further contradictions and their chosen
  sides. "$" in names follows RFC 7643 also in filter paths. ResourceType.name
  is case exact, as section 3.1 requires for meta.resourceType.
- 2026-12-21: The listed uniqueness of ResourceType.endpoint is implemented.
  Tests cover it, an inner "$" in filter paths and the case exact
  ResourceType.name.
- 2026-12-21: Verified erratum 8475 makes ResourceType.endpoint case exact
  and unique within the server. The provider publishes `uniqueness: server`
  again; the earlier reading that no passage supports it is withdrawn.
- 2026-12-21: The record names the contradiction between section 7 and the
  section 8.7.2 listing for the requiredness of Schema attributes. It also names
  the returned characteristic of Schema.id and the chosen side.
- 2026-12-22: The User and Group schemas list the common attributes `id`,
  `externalId` and `meta` with the characteristics of RFC 7643 section 3.1, as
  Dominic Kalkbrenner decided. The earlier listing followed section 8.7, which
  omits them.
- 2026-12-24: The confirmation names `uniqueness: server` for
  ResourceType.endpoint, as the decision and its test do. The case rule of
  ResourceType.name rests on verified erratum 8475 alone.
- 2026-12-24: A `display` of a host schema now takes the immutable default
  this record states. The code had published readWrite.
- 2026-12-24: The record names erratum 8924, held for document update on
  2026-10-12. The chosen reading stays. HTTP tests cover a custom attribute
  with an inner `$`.
- 2026-12-24: The record names erratum 6011. Its `readOnly` proposal is only
  reported, so `Group.members.display` keeps the immutable default of section
  2.4.
- 2026-12-24: The record names errata 8280 and 8281 on the meaning of REQUIRED.
  It also names the counter-reading for the three ServiceProviderConfig URLs and
  why it is not chosen. Behavior is unchanged.
- 2026-12-24: The record names `User.groups.display` as `readOnly`. The code
  already published it so.

### Implementation References

- [src/Doka.Scim/Resources/ScimIdentitySchemas.cs](../../src/Doka.Scim/Resources/ScimIdentitySchemas.cs)
- [tests/Doka.AspNetCore.Scim.Tests/SchemaDiscoveryTests.Representations.cs](../../tests/Doka.AspNetCore.Scim.Tests/SchemaDiscoveryTests.Representations.cs)
- [tests/Doka.Scim.Protocol.Tests/Resources/ScimBinaryValueTests.Certificates.cs](../../tests/Doka.Scim.Protocol.Tests/Resources/ScimBinaryValueTests.Certificates.cs)
- [tests/Doka.Scim.Tests/Discovery/ScimDiscoverySchemasTests.cs](../../tests/Doka.Scim.Tests/Discovery/ScimDiscoverySchemasTests.cs)
- [tests/Doka.Scim.Tests/ScimAttributeNameTests.cs](../../tests/Doka.Scim.Tests/ScimAttributeNameTests.cs)
- [src/Doka.Scim/Discovery/ScimDiscoverySchemas.cs](../../src/Doka.Scim/Discovery/ScimDiscoverySchemas.cs)
- [tests/Doka.AspNetCore.Scim.Tests/SchemaDiscoveryTests.ServiceRepresentations.cs](../../tests/Doka.AspNetCore.Scim.Tests/SchemaDiscoveryTests.ServiceRepresentations.cs)
- [tests/Doka.Scim.Protocol.Tests/Filters/ScimFilterParserTests.cs](../../tests/Doka.Scim.Protocol.Tests/Filters/ScimFilterParserTests.cs)

### Sources

- [RFC 7643, System for Cross-domain Identity Management: Core Schema](https://www.rfc-editor.org/rfc/rfc7643.html) (primary source; retrieved 2026-10-24). Sections 2.1, 2.3.6, 2.3.7, 2.4, 6, 7 and 8.7.
- [RFC Errata for RFC 7643](https://www.rfc-editor.org/errata/rfc7643) (primary source; retrieved 2026-10-25). Errata 6000, 6001 and 8358 and their status.
- [RFC 7643 Erratum 6011](https://www.rfc-editor.org/errata/eid6011) (primary source; retrieved 2026-12-24). Reported 2020-03-09, not verified; `Group.members.display` as a read-only string.
- [RFC 7643 Erratum 8475](https://www.rfc-editor.org/errata/eid8475) (primary source; retrieved 2026-12-21). Verified 2025-10-28; ResourceType name and endpoint case exact with uniqueness server.
- [RFC 7643 Erratum 8924](https://www.rfc-editor.org/errata/eid8924) (primary source; retrieved 2026-12-24). Held for document update 2026-10-12; a leading "$" in attribute names.
- [RFC 7643 Erratum 8280](https://www.rfc-editor.org/errata/eid8280) (primary source; retrieved 2026-12-24). Held for document update 2025-12-28; REQUIRED means that an attribute has a value.
- [RFC 7643 Erratum 8281](https://www.rfc-editor.org/errata/eid8281) (primary source; retrieved 2026-12-24). Held for document update 2025-12-28; `required` names the attributes a PUT request must specify.
