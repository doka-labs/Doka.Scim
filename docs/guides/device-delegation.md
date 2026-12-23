# Delegate device access and map device identifiers

This guide lets further clients act on a Device or EndpointApp and connects a
service that depends on a device identifier.

## Delegate rights on a device

The SCIM client that creates a Device or EndpointApp is its creator within the
tenant and provisioning source. A host that allows delegation registers
`IScimDeviceGrantAuthority`. Its administrative service calls
`ScimDeviceAdministration<TContext>.ChangeAsync` with the recipient, allowed
methods and expected grant generation.

For example, an administrator can grant read access while the creator grants
PATCH. Removing the creator's grant leaves the administrator's read grant in
force. Read, PUT, PATCH and DELETE are separate rights: deleting a Device or
EndpointApp requires the creator identity or a delegation that includes
`ScimDeviceDelegatedOperations.Delete`.

## Suspend grants of a retired creator

By default, delegations persist through credential rotation and creator
retirement. Hosts that want automatic suspension on confirmed permanent
retirement register `IScimDeviceCreatorLifecycleAuthority` and deliver a trusted
decision to `ReconcileCreatorAsync`.

Bind the decision to the tenant, source, stable creator identity and its
incarnation. Supply the previous and new revision, an opaque evidence ID and the
effective policy generation. Replaying an accepted decision is idempotent.
Correcting a retirement resumes eligible creator-derived grants. Independent
grants, manual pauses and explicit revocations retain their own effect.

## Map a device identifier to a service

A uniqueness claim grants no right to control a physical device. For an
identifier-dependent service, register a
`ScimManufacturerTargetMapping<TContext>` as an `IScimResourceMapping<TContext>`
(or as the handler of `AddScimSharedTransactionMapping`).

Its resolver examines current rights and relevant cross-source assignments. Its
effect receives a single verified binding, revision and authorization evidence
for this exact device revision and mapping generation. Zero, ambiguous or
mismatched bindings return 409 and roll back the source write.

An explicitly agreed aggregation must produce one authorized decision with its
own evidence. For an external target, stage a durable obligation in the
transaction and have the receiver revalidate the historic binding against
current authority before applying it.
