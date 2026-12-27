---
id: D-026
status: implemented
date: 2026-12-27
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Service access, enterprise endpoints, voucher handling, creator rights and deletion of RFC 9944 devices and EndpointApps"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-026 -- Bind device service access to one authorized enrollment

## Context and Problem Statement

RFC 9944 lets a control or telemetry service authenticate EndpointApps by token
or by a prearranged external mechanism. It can also authenticate them by
certificate subject or SAN dNSName with a reverse DNS check. It leaves several
decisions to the server:

- When several dNSNames or EndpointApp bindings match one connection, "it is
  left to server implementations to address any authorization conflicts".
- The reverse DNS check needs current PTR data, but the RFC does not say what
  happens when a refresh fails after the data expired.
- Section 7.6.1 says of both enterprise endpoint URLs that "the uniqueness is
  enforced by the enterprise". The SCIM service of the provider is the
  enterprise's system, so the provider enforces it.
- The server "MUST know how to process" an FDO voucher, "either directly or by
  forwarding it along to an owner process".
- Section 8.3 says that only the creating clients or those they authorize
  SHOULD read the objects, and section 8.4 RECOMMENDS the same policy for
  updates. The RFC does not say what happens to `Device.applications`
  references when an EndpointApp is deleted.

Which defaults does the provider apply, and what can a host change?

## Decision Drivers

- A connection is admitted only on evidence that points to exactly one
  authorized enrollment, unless the host explicitly aggregates.
- Missing or expired evidence never admits by itself.
- Duties the RFC assigns to the enterprise are enforced by the provider.
- Ownership of a provisioned EndpointApp stays with its creator unless the
  host delegates it.
- Deleting an EndpointApp never changes Devices the caller is not authorized
  to change.

## Considered Options

- Unique endpoints always. By default one unambiguous binding, fresh evidence,
  owner-forwarded vouchers, creator rights and reference-preserving deletion.
  Each default has an explicit host alternative
- Most specific matching binding and the last good DNS answer during refresh
  failures
- Strict reference integrity by default

## Decision Outcome

Chosen option: "Unique endpoints always. By default one unambiguous binding,
fresh evidence, owner-forwarded vouchers, creator rights and
reference-preserving deletion. Each default has an explicit host alternative",
because every default fails closed on authorization and leaves data in place.
Each alternative is a named host decision.

The provisions of this decision are:

- Service access requires one unambiguous binding. A trusted host policy may
  resolve ambiguity to a single binding or explicitly aggregate a named set.
  Every selected binding must pass its own authentication before any permission
  is used. A policy change during validation invalidates the pending decision.
- The reverse DNS check uses PTR data only within its original expiry by
  default; a zero-TTL answer counts for the current probe only. A host can set a
  finite serve-stale interval measured from the original expiry. It applies only
  after a failed refresh with trusted provenance and matching earlier positive
  data. A fresh negative answer ends eligibility. Without qualified evidence the
  connection is not admitted.
- Enterprise endpoint URLs are unique per tenant, as section 7.6.1 requires.
  A write that would assign a control or telemetry URL a second time returns
  HTTP 409 with `scimType` `uniqueness`, and discovery publishes
  `uniqueness: server`. No host option turns this off.
- An FDO voucher is forwarded to a configured FDO owner route by default. A
  registered host component can process it directly instead. A write whose
  collection has no route, or an ambiguous one, returns HTTP 503. The
  protected voucher copy has a lifetime that starts with the write. A transfer
  that cannot run records whether the copy expired, is missing, cannot be
  opened or was withdrawn, or whether its route is not proven. A transfer
  belongs to the route that staged it, including the Device collection; no other
  route delivers, ends or removes it. The copy is erased when the transfer ends or
  its lifetime passes, and its row stays without the voucher for a retention
  period. Only a worker of the active delivery policy cleans up, at most 100
  transfers in each pass.
- The SCIM client that creates a Device or EndpointApp is its creator within
  its tenant and source. Reads, changes and deletions require current host
  rights plus that creator identity or a valid delegation. This follows
  RFC 9944 sections 8.3 and 8.4. A delegation names deletion as a right of
  its own, next to read, patch and replace. Delegations persist through
  credential rotation and creator retirement by default; a host can suspend
  them on a confirmed permanent retirement.
- Deleting an EndpointApp keeps existing `Device.applications` references by
  default; those references grant nothing further. A host can restrict the
  deletion while references exist, or authorize a cleanup that removes the
  references in the same commit. Removing the last application of a Device
  returns HTTP 409.

### Consequences

- Good, because an ambiguous or stale identity never yields access.
- Good, because each enterprise endpoint URL identifies one Device of a
  tenant, and existing FDO owners work without extra configuration.
- Good, because a deleted EndpointApp leaves the Devices of other callers
  untouched.
- Bad, because a deployment with several matching bindings must supply a
  policy before any of them can be admitted.
- Bad, because a DNS outage after the PTR expiry denies connections until the
  host configures a serve-stale interval.
- Bad, because a telemetry collector shared by many devices needs a distinct
  URL per Device of a tenant.
- Bad, because Devices can keep references to EndpointApps that no longer
  exist until a host restricts or cleans up deletions.

### Confirmation

Checks already performed by the test suites:

- `ScimEndpointAccessTests` admits an aggregation whose members all hold current
  grants. It denies two matching bindings without aggregation and denies an
  aggregation member of another tenant. It admits a fresh PTR answer. It admits
  an expired PTR answer after a temporary failure only within a configured
  maximum staleness, and denies it without one. It denies stale NODATA and
  counts a zero-TTL answer for the current probe only.
- `ScimEnterpriseEndpointSpecification.Uniqueness` returns HTTP 409
  `uniqueness` for a second device on an endpoint, also under concurrent
  creations.
- `ScimFdoDeliverySpecification` returns HTTP 503 for a device outside the
  owner route and hands the committed voucher to the owner once. The voucher
  stays out of the journal and responses. The class also tells an expired, a lost
  and an unauthorized transfer apart, and erases ended copies.
- `ScimFdoTransferSpecification.CleanupPass` lets a worker of an earlier
  generation run after a newer one was activated; it changes no transfer. A pass
  over a backlog of expired, settled and outlived transfers handles 100 in total
  and some of each kind.
- `ScimDeviceCredentialTests` stores a Device whose voucher a host component
  processed directly, together with the effect of that component.
- `ScimDeviceGrantSpecification` and `ScimDeviceCreatorSpecification` cover
  creator and administrative grants for reads and changes, their withdrawal
  and the correction of a creator retirement.
- `ScimEnterpriseEndpointSpecification` keeps a stored reference on later device
  writes after its app was deleted.
- `ScimEnterpriseEndpointSpecification.ReferenceDeletion` returns HTTP 409 for a
  restricted deletion and for the only app of a device. An unauthorized cleanup
  returns HTTP 403. An authorized cleanup deletes the app and its references
  together.

- `ScimDeviceGrantsSpecification.Delete` lets the creator and a delegation
  with the deletion right delete a Device. A peer without that right
  receives an error, and the Device remains.
- `ScimEnterpriseEndpointSpecification.Uniqueness` accepts a device on the
  shared endpoint URL in another tenant.

## Pros and Cons of the Options

### Unique endpoints always. By default one unambiguous binding, fresh evidence, owner-forwarded vouchers, creator rights and reference-preserving deletion. Each default has an explicit host alternative

- Good, because the defaults fail closed for access and keep data unchanged.
- Good, because every relaxation is an explicit, versioned host choice, and
  the RFC uniqueness of enterprise endpoints holds without one.
- Bad, because hosts with unusual topologies have to configure more. A DNS
  outage beyond the PTR expiry denies connections unless the host set a
  serve-stale interval.

### Most specific matching binding and the last good DNS answer during refresh failures

Certificate mapping in web servers commonly picks the most specific match. DNS
resolvers that implement RFC 8767 serve stale answers while the authoritative
servers are unreachable.

- Good, because connections keep working through DNS outages and overlapping
  wildcard bindings.
- Good, because no host policy is needed to resolve the common overlap of a
  specific and a wildcard dNSName.
- Bad, because "most specific" has no defined order between a subject match,
  several SAN entries and several EndpointApps. The chosen binding would
  therefore depend on the provider's ranking rather than on an authorization
  decision.
- Bad, because a stale positive answer keeps admitting a peer whose PTR record
  was already changed or removed, for as long as the outage lasts.

### Strict reference integrity by default

An EndpointApp cannot be deleted while a Device references it, as a database
foreign key would enforce.

- Good, because no Device ever references a missing EndpointApp.
- Bad, because it blocks deleting an EndpointApp that Devices still reference.
- Bad, because deleting a compromised EndpointApp would first require
  changing every referencing Device, which the caller may not be allowed to
  write.

## More Information

The schema readings of devices are recorded in
[D-025](D-025-read-ambiguous-rfc-9944-device-attribute-rules.md).
The configuration is described in
[Admit EndpointApps at control and telemetry services](../guides/endpoint-services.md)
and [Delegate device access and map device identifiers](../guides/device-delegation.md).

### Re-evaluation Triggers

- An erratum or revision of RFC 9944 defines the handling of authorization
  conflicts or the deletion of referenced EndpointApps.
- A supported deployment needs serve-stale PTR data by default.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner as six closed decisions
  of the project specification before implementation.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-20: The context now quotes RFC 9944 sections 7.6.1, 8.3 and 8.4; the
  earlier text said the RFC is silent on read and change rights.
- 2026-12-20: Deletions require the creator identity or a delegation with a
  deletion right of its own; the check and its test are pending.
- 2026-12-20: Enterprise endpoint URLs are unique per tenant by default,
  because the provider is the enterprise's system that section 7.6.1 names.
  The option title now says unique endpoints. The code and its tests are
  pending.
- 2026-12-21: The deletion right and the endpoint uniqueness per tenant are
  implemented with their tests. A test for another tenant stays pending.
- 2026-12-21: The acceptance of an endpoint URL in another tenant has its
  test.
- 2026-12-24: The options say that endpoint uniqueness has no host
  alternative, as the provisions do since 2026-12-20. Behavior is unchanged.
- 2026-12-24: A failed voucher transfer records its reason, and ended voucher
  copies are erased in every case.
- 2026-12-26: A voucher transfer is bound to its route including the collection.
  `ScimFdoDeliverySpecification` proves it with two collections of one owner.
- 2026-12-27: The cleanup of voucher transfers requires the active delivery
  policy and handles at most 100 transfers in each pass.

### Implementation References

- [src/Doka.EntityFrameworkCore.Scim/EndpointServices/ScimEndpointAccessEvaluator.cs](../../src/Doka.EntityFrameworkCore.Scim/EndpointServices/ScimEndpointAccessEvaluator.cs)
- [src/Doka.EntityFrameworkCore.Scim/EndpointServices/ScimEndpointSelection.cs](../../src/Doka.EntityFrameworkCore.Scim/EndpointServices/ScimEndpointSelection.cs)
- [tests/Doka.EntityFrameworkCore.Scim.Tests/EndpointServices/ScimEndpointAccessTests.cs](../../tests/Doka.EntityFrameworkCore.Scim.Tests/EndpointServices/ScimEndpointAccessTests.cs)
- [tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Devices](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Devices)
- [tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/ScimFdoDeliverySpecification.cs](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/ScimFdoDeliverySpecification.cs)
- [tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Devices/ScimDeviceGrantsSpecification.Delete.cs](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Devices/ScimDeviceGrantsSpecification.Delete.cs)
- [tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Devices/ScimEnterpriseEndpointSpecification.Uniqueness.cs](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Devices/ScimEnterpriseEndpointSpecification.Uniqueness.cs)

### Sources

- [RFC 9944, section 6.3.1, certificateInfo](https://www.rfc-editor.org/rfc/rfc9944.html#section-6.3.1) (primary source; retrieved 2026-10-24). Reverse lookup for a dNSName and authorization conflicts left to the server.
- [RFC 9944, section 7.6.1, Endpoint Applications Extension Schema](https://www.rfc-editor.org/rfc/rfc9944.html#section-7.6.1) (primary source; retrieved 2026-10-24). The uniqueness of the enterprise endpoint URLs is enforced by the enterprise.
- [RFC 9944, section 8, Security Considerations](https://www.rfc-editor.org/rfc/rfc9944.html#section-8) (primary source; retrieved 2026-10-24). Reads SHOULD be limited to creators and those they authorize, and updates follow the same policy.
- [RFC 9944, section 7.4, FIDO Device Onboard Extension](https://www.rfc-editor.org/rfc/rfc9944.html#section-7.4) (primary source; retrieved 2026-10-24). The server processes the voucher directly or forwards it to an owner process.
- [RFC 8767, Serving Stale Data to Improve DNS Resiliency](https://www.rfc-editor.org/rfc/rfc8767.html) (primary source; retrieved 2026-12-15). Serve-stale measured from expiry after a failed refresh.
