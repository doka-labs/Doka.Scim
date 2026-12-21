# Custom attribute uniqueness

A custom string, integer, decimal or reference can declare `ScimUniqueness.Server` or `ScimUniqueness.Global`. In a store shared by several inventories, server claims apply to one tenant and source. Global claims span all inventories sharing the store. A global identifier used across independent installations needs coordination by its issuer. The resource and its attribute claims are committed together. Removing a value releases its claim.

Concurrent creates can contend even when their values belong to independent
inventories. After a confirmed rollback, a conflicting committed attribute
claim produces HTTP 409 with `scimType: uniqueness`. A recognized database
serialization conflict with no confirmed conflicting claim can produce HTTP
503. A caller can retry that rolled-back create in a fresh request.

For existing data, first deploy the policy-aware writer and its migration to every application instance. From a host administration service, call `ActivateAttributeUniquenessAsync` with the proposed catalog, the previously deployed schema and a trusted authorization decision:

```csharp
int added = await store.ActivateAttributeUniquenessAsync(scope, catalog, previousAssetSchema, "tags.code",
    (actor, schema, path, mode) => host.CanActivateUniqueness(actor, schema, path, mode), cancellationToken);
```

To strengthen an active server rule to global uniqueness, supply the existing
server schema as the previous descriptor and the global schema in the catalog.
For example, two sources may each have assigned the same case-insensitive
code. The attempted activation returns a SCIM uniqueness conflict and both
source rules remain effective. Resolve the duplicate through an authorized
resource write and repeat the activation. After a successful activation,
writers using the former server descriptor receive HTTP 503 on affected
creates. A writer using the global descriptor receives HTTP 409 when another
inventory owns the value.

The operation reads the affected inventory in one unit: serializable on SQLite, PostgreSQL and SQL Server, repeatable read with explicit locking reads of the inventory on MariaDB and MySQL ([D-011](../decisions/D-011-run-mariadb-and-mysql-units-at-repeatable-read-with-explicit-locks.md), "Transaction isolation" in [hosting](../hosting.md#transaction-isolation)). A host check that takes part in the decision and runs on MariaDB or MySQL reads a snapshot unless it locks its own rows. For global scope the catalog must cover all affected resource types in the database, and the host must authorize the global operation. The selected field keeps its type, comparison rules and protection. Protected attributes use the same host key and source binding as normal writes.

If inventories use different endpoint catalogs, pass the overload with a tenant/source reference-type resolver. For reference fields, the check uses each inventory's stored service base and verifies the supplied catalog against its persisted digest. Declare one type per reference collection. For example, if the source declares a custom Worker at `/%55sers`, a reference to `/Users/123` identifies a Worker. Registering both Worker and User at those equivalent paths is ambiguous.

For ordinary references, activation checks the persisted equality key,
sort key and sort bucket against the assigned URI. A mismatch raises an
`InvalidOperationException` and nothing is claimed. A changed resource written
through the provisioning service rebuilds its ordinary attribute indexes and
has the usual revision, journal and mapping effects of a resource update.

When activating a new uniqueness rule for an ordinary integer or decimal,
the store derives its expected order from the original JSON number. It
checks the persisted numeric order bytes, sort key and sort bucket before
claiming the value. For example, `12.300` and `1.23e1` claim the same
decimal value.

Activation adds the historical claims and enables the policy in one transaction. Duplicate values produce a SCIM conflict and roll back all changes. Resolve duplicate assignments through the normal provisioning service and repeat. Repeating an activation of an active rule returns zero. A database serialization failure can be retried from a fresh context. Publish the matching discovery and writer descriptors once activation succeeds. A policy-aware host with the old descriptor rejects subsequent affected writes with HTTP 503. [RFC 7643 sections 2.3 and 7](https://www.rfc-editor.org/rfc/rfc7643.html#section-7)
