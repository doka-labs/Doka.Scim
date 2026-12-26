---
id: D-025
status: implemented
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Interpretation of RFC 9944 device and EndpointApp attributes where the RFC is contradictory or leaves a choice"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-025 -- Read ambiguous RFC 9944 device attribute rules

## Context and Problem Statement

RFC 9944 defines the Device and EndpointApp resources and their extensions.
It describes each attribute in prose, in tables, in JSON schema listings and in
informative OpenAPI appendices. Several attributes leave the provider a choice,
or these sources disagree:

- The prose of section 6.3.1 calls `certificateInfo.subjectName` not required
  and not case sensitive. Table 2 and the JSON schema mark it required and
  `caseExact: true`. The name refers to the certificate subject of
  RFC 5280, but the RFC does not fix a text form for a distinguished name.
- The return paragraph for `certificateInfo` says multivalued while Table 2
  says single-valued.
- Sections 7.1.1 and 7.2.1 call `BLE.deviceMacAddress` and
  `DPP.deviceMacAddress` "a unique 48-bit value". Section 7.1.1 calls the IRK
  "unique to each device". Tables 3 and 4 and the BLE JSON listing
  give their uniqueness as `Manufacturer`, a value RFC 7643 section 7 does not
  define.
- Section 7.1.3 says that each BLE pairing extension contains the common
  attributes `id`, `externalId` and `meta` of section 2.1. Figure 5 nests the
  pairing data inside the Device without them.
- Section 7.6.2 formats `Device.applications.value` as a UUID that equals the
  `id` of the EndpointApp. The RFC does not address EndpointApps that no
  Device references.
- The Zigbee address example uses a 64-bit EUI-64, while the text refers to
  the BLE address style, and an appendix describes an older compact form.
- The JustWorks pairing method needs an explicit `key: null`, which conflicts
  with the general rule that null means unassigned. The data type of pairing
  metadata is not stated normatively.
- The main text of section 7.1.3 calls the passkey an integer and gives the
  string pattern `^[0-9]{6}$` for it; an appendix uses a string.
- The JSON and OpenAPI representations of several attributes differ from the
  main text.
- A new EndpointApp with accepted certificate information may or may not
  receive an additional client token.

Which reading does the provider accept, store and publish for each of these
attributes?

## Decision Drivers

- One canonical definition per attribute, used by discovery, validation,
  codecs, PATCH, queries, output and storage alike.
- The normative main text takes precedence over examples and informative
  appendices.
- A value that identifies the same certificate subject or device is not
  rejected or split because of spelling.
- Uniqueness follows what the main text says of each attribute.
- Every Device keeps one `id`, `externalId` and `meta`, and its pairing data
  stays typed.
- Device references to EndpointApps can be validated without a lookup.
- Secrets and credentials are never invented by a reading.

## Considered Options

- Main text as canonical form, with the least restrictive safe reading where
  it is silent
- JSON schema listings and OpenAPI appendices as canonical form
- Separate pairing resources and UUIDs for every EndpointApp

## Decision Outcome

Chosen option: "Main text as canonical form, with the least restrictive safe
reading where it is silent", because one form per attribute keeps every consumer
consistent. The main text is the normative part of the RFC. Each reading accepts
what real devices and certificates carry, and references and authorization stay
unambiguous.

The provisions of this decision are:

- `certificateInfo` is an optional single complex object; accepted
  certificate information is returned.
- `certificateInfo.subjectName` is optional and `caseExact: false`, as the
  prose of section 6.3.1 says. Table 2 and the JSON schema lose to the main
  text in both characteristics. The enrollment authority of the host receives
  a missing or null name as null and decides. Its distinguished name
  string follows RFC 4514. Matching compares the ordered RDN sequence with
  unordered attribute value sets, using the LDAP string preparation of
  RFC 4518 for case-ignoring directory strings.
- `BLE.deviceMacAddress`, `BLE.irk` and `DPP.deviceMacAddress` are unique
  per tenant, as sections 7.1.1 and 7.2.1 call them unique. Discovery
  publishes them with `uniqueness: server`, the RFC 7643 value nearest to
  `Manufacturer`. A write that would duplicate one returns HTTP 409 with
  `scimType` `uniqueness`. No host option turns this off.
- The BLE pairing methods are typed sub-structures of the same Device. `id`,
  `externalId` and `meta` exist once on the Device, as Figure 5 shows, and
  not in each pairing extension as section 7.1.3 says. Also, a pairing schema
  cannot be registered as a base schema or as an extension of its own.
- New EndpointApp identifiers are UUIDs by default. A host can allow opaque
  identifiers for standalone EndpointApps in named inventories; a Device can
  still reference only an EndpointApp whose identifier is a UUID.
- A Zigbee address is a 64-bit EUI-64 written as eight colon-separated hex
  octets; the BLE reference describes the notation style, not a 48-bit form.
- The JustWorks method carries an explicit `key: null`, which is validated per
  operation and kept apart from an unassigned method. No scalar or credential
  value is assigned. Pairing metadata uses integers.
- A PATCH that takes a method out of `pairingMethods` also ends the stored
  data of that method. Data that the same operation sends for a method outside
  the selection returns HTTP 400.
- A passkey is an integer from 0 to 999999, as the main text types it. The
  six-digit pattern of the main text governs its written form: six ASCII
  digits with leading zeros. It is compared and stored numerically.
- The ten inventoried JSON and OpenAPI representations and `mudUrl` follow the
  canonical main text definitions; SCIM metadata, JSON schema composition and
  OpenAPI annotations are judged separately, and appendices are not used as
  generator input.
- A new EndpointApp with accepted `certificateInfo` and no trusted existing
  token receives no additional `clientToken` by default. Issuing both is
  configurable and then requires both proofs.

### Consequences

- Good, because every consumer of an attribute sees the same type and form.
- Good, because certificates whose subject differs only in case or attribute
  value order match the same EndpointApp.
- Good, because each manufacturer address and IRK identifies one Device of a
  tenant, as the main text says.
- Good, because a pairing method never becomes a resource with its own version
  and lifecycle.
- Good, because no credential is generated where certificate authentication
  was agreed.
- Bad, because clients generated from the OpenAPI appendix can send forms the
  provider rejects.
- Bad, because devices with cloned or reused addresses cannot be provisioned
  twice in one tenant.
- Bad, because an EndpointApp with an opaque identifier cannot be referenced
  by a Device.
- Bad, because the readings rest on the main text and draft history, not on an
  official correction of the conflicting passages.

### Confirmation

Checks already performed by the test suites:

- `ScimDeviceSchemasTests` publishes `certificateInfo` as one optional object
  with a case-insensitive subject and `mudUrl` as case-exact text.
  `ScimCertificateDirectoryTests` matches every RDN and multi-valued member. It
  rejects a missing member and another RDN order. It follows the stored value
  preparation for a common name variant.
- `ScimManufacturerSpecification.Uniqueness` creates one and rejects the
  other of two concurrent duplicates.
- `ScimResourceCatalogTests` rejects a BLE pairing method as a base schema and
  as a Device extension.
- `ScimResourceIdAllocatorTests` returns an opaque identifier only for a
  trusted inventory, rejects an opaque EndpointApp identifier elsewhere and
  rejects a non-canonical EndpointApp UUID before persistence.
- `ScimDeviceValueValidatorTests` accepts a Zigbee address with eight full
  octets and rejects other forms. It accepts an explicit null JustWorks key and
  rejects a missing or non-null key. It accepts passkeys in range and formats
  them with six digits. It requires an HTTPS `mudUrl`.
- `ScimInstalledEndpointTests` chooses certificate authentication without
  dual readiness and both with it.

- `ScimDeviceSchemasTests` and `ScimAsyncJourneyTests.DeviceCoreSchema`
  publish `subjectName` with `required: false`.
  `ScimAsyncJourneyTests.EndpointSchema` creates an EndpointApp whose
  `certificateInfo` has no `subjectName` and rejects an invalid one.
  These requests run through the shipped enrollment policy, also with a null
  name.

- `ScimManufacturerSpecification.Uniqueness` returns HTTP 409 `uniqueness`
  for a second Device with the same MAC address or IRK in one tenant, also
  across sources and collections.
- `ScimIdentityJourneyTests.GetEthernetSchema_Discovery_PublishesOneRequiredCaseInsensitiveNonUniqueAddress`
  publishes the Ethernet MAB address with `uniqueness: none`, as Table 5
  states, and
  `ScimIdentityJourneyTests.PostEthernetDevice_AddressAlreadyInUse_CreatesASecondDeviceWithThatAddress`
  and `ScimIdentityJourneyTests.PatchEthernetDevice_AddressOfAnotherDevice_Returns200`
  accept a shared address.

- `ScimDeviceStorageSpecification` deselects a passkey method with PATCH, finds
  its stored key erased, and refuses a later selection without new data.
  `ScimIdentityJourneyTests.Bluetooth` refuses data outside the selection.

- `ScimManufacturerSpecification.Tenants` accepts the same MAC address and
  IRK in another tenant and still rejects them in the same tenant.

## Pros and Cons of the Options

### Main text as canonical form, with the least restrictive safe reading where it is silent

- Good, because each attribute has one normative source and one stored form.
- Good, because a reading narrows the input only where the main text does.
- Bad, because some appendix examples become invalid input.

### JSON schema listings and OpenAPI appendices as canonical form

Implementations that generate their models and validators from the published
listings follow the machine-readable form wherever it differs from the prose.

- Good, because discovery, validators and generated clients come from one
  machine-readable source without hand-written readings.
- Good, because clients generated from the appendices interoperate without
  rejections.
- Bad, because `subjectName` would compare case-exactly, so the same
  certificate subject in another spelling would not match its EndpointApp,
  against the prose of section 6.3.1.
- Bad, because the appendices are informative and partly describe older draft
  forms, such as the compact Zigbee address and the string passkey.
- Bad, because the listings leave uniqueness, pairing resource status and
  identifier formats open just as the prose does, so those readings are still
  needed.

### Separate pairing resources and UUIDs for every EndpointApp

Pairing methods are their own resources, and every EndpointApp identifier is a
UUID.

- Good, because every identifier has one checkable form.
- Bad, because pairing resources would get their own `id`, `meta` and version
  and could drift apart from the Device they belong to.
- Bad, because standalone EndpointApps whose identifiers are assigned by
  another system could not be provisioned with those identifiers.

## More Information

Service access, enterprise endpoints, voucher delivery, creators and deletion
are recorded in
[D-026](D-026-bind-device-service-access-to-one-authorized-enrollment.md).
The guide [Admit EndpointApps at control and telemetry services](../guides/endpoint-services.md)
describes the configuration.

### Re-evaluation Triggers

- An erratum or revision of RFC 9944 settles any of these conflicts, the
  subject name characteristic or the uniqueness of manufacturer identifiers.
- A supported client relies on an appendix form.
- A supported deployment needs Devices to reference EndpointApps with opaque
  identifiers.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: It records readings of RFC 9944 that Dominic Kalkbrenner
  accepted as closed decisions of the project specification before
  implementation.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-20: The context now quotes four RFC passages correctly. They cover the
  uniqueness of manufacturer identifiers, the pairing extensions against
  Figure 5, the passkey pattern and the UUID format of EndpointApp references.
- 2026-12-20: subjectName follows the main text in both characteristics and
  becomes optional; the code change is pending.
- 2026-12-20: MAC addresses and IRKs are unique per tenant by default, as the
  main text calls them unique, with HTTP 409 uniqueness and published
  uniqueness server. The code and its tests are pending.
- 2026-12-21: The uniqueness of MAC addresses and IRKs per tenant is
  implemented with its tests. A test for another tenant and the optional
  subjectName stay pending.
- 2026-12-21: The optional subjectName and the acceptance of a MAC address
  or IRK in another tenant are implemented with their tests.
- 2026-12-21: The Ethernet MAB address keeps `uniqueness: none` as Table 5
  states; the confirmation names the tests that publish it and accept a
  shared address.
- 2026-12-24: The rejected option no longer lists unique manufacturer
  addresses, because they are part of the decision since 2026-12-20. The
  options are renamed to match the provisions.
- 2026-12-24: The shipped enrollment policy passes a missing or null
  `subjectName` to the authority. It refused such a request before, against
  the provision of 2026-12-20.
- 2026-12-24: A PATCH can end a pairing method that has stored data. The write
  was refused before, although `pairingMethods` is mutable.

### Implementation References

- [src/Doka.Scim/Devices/ScimDeviceSchemas.cs](../../src/Doka.Scim/Devices/ScimDeviceSchemas.cs)
- [tests/Doka.Scim.Tests/Devices/ScimDeviceSchemasTests.cs](../../tests/Doka.Scim.Tests/Devices/ScimDeviceSchemasTests.cs)
- [tests/Doka.Scim.Tests/Devices/ScimDeviceValueValidatorTests.cs](../../tests/Doka.Scim.Tests/Devices/ScimDeviceValueValidatorTests.cs)
- [tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/ScimManufacturerSpecification.cs](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/ScimManufacturerSpecification.cs)
- [tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/ScimManufacturerSpecification.Uniqueness.cs](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/ScimManufacturerSpecification.Uniqueness.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.Ethernet.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.Ethernet.cs)
- [src/Doka.Scim/Devices/ScimDeviceValueValidator.cs](../../src/Doka.Scim/Devices/ScimDeviceValueValidator.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Async/ScimAsyncJourneyTests.EndpointSchema.cs](../../tests/Doka.AspNetCore.Scim.Tests/Async/ScimAsyncJourneyTests.EndpointSchema.cs)
- [src/Doka.Scim.Protocol/Patch/ScimPatchApplicator.Pairing.cs](../../src/Doka.Scim.Protocol/Patch/ScimPatchApplicator.Pairing.cs)
- [tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Devices/ScimDeviceStorageSpecification.Pairing.cs](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Devices/ScimDeviceStorageSpecification.Pairing.cs)
- [tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/ScimManufacturerSpecification.Tenants.cs](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/ScimManufacturerSpecification.Tenants.cs)

### Sources

- [RFC 9944, Device Schema Extensions to the SCIM Model](https://www.rfc-editor.org/rfc/rfc9944.html) (primary source; retrieved 2026-10-24). Device, EndpointApp and pairing schemas, `subjectName` in section 6.3.1 and Table 2, JSON listings and informative appendices.
- [RFC 4514, LDAP: String Representation of Distinguished Names](https://www.rfc-editor.org/rfc/rfc4514.html) (primary source; retrieved 2026-12-15). Text form of a distinguished name.
- [RFC 4518, LDAP: Internationalized String Preparation](https://www.rfc-editor.org/rfc/rfc4518.html) (primary source; retrieved 2026-12-15). Preparation of directory strings for matching.
