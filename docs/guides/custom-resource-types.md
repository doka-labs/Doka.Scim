# Add custom resource types and attributes

This guide adds an extension, a custom resource type and generated values to the
resources a host serves.

## Choose a schema URI

For an application-owned extension, choose a stable absolute schema URI in a
namespace your organization controls. For example, an organization controlling
`directory.example` could use `https://directory.example/schemas/payroll`.

Use that exact identifier in the resource's `schemas` array and as the JSON
property containing the extension. A qualified attribute appends a colon and its
name, such as `https://directory.example/schemas/payroll:costCenter`. For
discovery, follow the schema's advertised location or encode the entire
identifier as one segment after `/Schemas/`.

Registering a descriptor with the host exposes it in that SCIM deployment.
Assigning a new identifier under `urn:ietf:params:scim` follows a separate IETF
registration process. The `core` namespace is reserved for SCIM specifications.
New core and API schema registrations require designated expert review and
publication in an RFC. [RFC 7643 sections 10.2.1 and
10.3.1](https://www.rfc-editor.org/rfc/rfc7643.html#section-10.2.1)

## Mount the resource types

For custom resource types, construct an immutable `ScimResourceCatalog` with the
actual base and extension descriptors. Pass `catalog.ResourceTypes` to
`MapScimProvider` and grant the same descriptor instances in
`ScimDiscoveryAccess`. Register only resource types actually exposed by the
host.

Resource type names are case-exact. For example, a host can register `Badge` at
`/Badges` and `badge` at `/Passes`, even when both use the same schema. Supply
the intended resource type in each grant. Their collection routes must still be
distinct under ASP.NET Core routing, and each type has its own discovery ID.
[RFC 7643, corrected section
6](https://www.rfc-editor.org/rfc/inline-errata/rfc7643.html#section-6)

A collection keeps its endpoint once resources are stored; see [Routes and
service
address](../reference/routes.md#collection-endpoints-of-stored-resources).

## Set the catalog for typed references

Bind `ScimProvisioningScope.ReferenceTypes` to the stable source catalog when
custom resource endpoints participate in typed reference comparisons. Keep that
catalog constant across callers; field and object authorization remain per
request. [SCIM resource types and
extensions](https://www.rfc-editor.org/rfc/rfc7643.html#section-3.2)

## Add a custom Device collection

For a custom Device collection, use `ScimDeviceSchemas.Device` as its base and
select the supported Device extensions. The six standard containers are
optional. The four BLE pairing methods belong inside the BLE container.

Resource type construction checks this placement for the registered RFC 9944
identifiers. The publisher of a new Device extension is responsible for its IANA
registration. Type construction performs no online registry lookup. [RFC 9944
section 7](https://www.rfc-editor.org/rfc/rfc9944.html#section-7)

## Generate a read-only value

To issue a value such as a service-owned employee key, declare the custom
attribute as `readOnly` in the registered schema. Register an
`IScimReadOnlyAttributeGenerator<TContext>` in the host's dependency injection
container for that store context. Its `GenerateAsync` method receives the
reserved resource ID, the current tenant and source, and the active
transaction's context. Match the resource type and source before assigning
values. Return an empty dictionary for other resources.

The dictionary uses JSON Pointers into the new resource. For example,
`/urn:example:employee/employeeKey` assigns a field of an extension and
`/serial` assigns a field of a custom base schema. Use the spelling declared in
the schema.

A required read-only field needs an assigned value for creation to succeed. Its
ordinary searchable value and uniqueness claim are committed with the resource.
The transaction can retry, so any external delivery belongs after commit.

On PUT and PATCH the provider preserves generated read-only values for retained
list entries. A newly added entry can receive its own required or optional
value. For example, a generator can supply `/badges/2/serial` for the third
badge in the current resource. The index identifies the entry in this write. On
a later reorder the provider uses the entry's matching identity to preserve its
existing serial.

### Generate children of an encrypted attribute

For children of an encrypted complex attribute, implement
`GeneratePrivateChildrenAsync` when the generator needs the current list
positions. Its `targets` argument supplies the eligible JSON Pointers for this
resource in the current transaction. The host can return an assignment for each
target while the provider keeps the private parent and its sibling values inside
protected storage.
