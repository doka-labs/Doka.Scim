# Accept duplicate JSON members from a known client

Doka.Scim rejects repeated member names by default, including identical values
and equivalent JSON escapes. Resource and operation attribute names use SCIM
matching rules. Registered schema containers retain their distinct namespace
identities. An otherwise valid JSON object rejected solely for duplicate names
receives a SCIM 400 response without a `scimType`. A Bulk operation that
contains the error has its own error result.

A host can qualify a particular client that sends a known duplicate. The same
authority also serves [member agreements](client-member-agreements.md).
Implement `IScimClientAgreementAuthority.IdentifyClient` using the host's
authenticated principal and authorized provisioning scope. Register that
implementation and a `ScimDuplicateAgreement` for each approved method and
route. For example:

```csharp
services.AddSingleton<IScimClientAgreementAuthority, ApplicationDuplicateAuthority>();
services.AddSingleton(new ScimDuplicateAgreement(
    tenantId: "example", sourceId: "hr", clientId: "hr-feed", method: "POST",
    endpoint: "/Users", version: "2026-01",
    paths: new Dictionary<string, ScimDuplicateChoice> { ["/userName"] = ScimDuplicateChoice.Last }));
```

This rule selects the last submitted `userName` on direct User creation for that
connection. A PUT, PATCH, search or Bulk request requires its own agreement. For
a Bulk User creation the equivalent path is
`/Operations/*/data/POST/Users/userName`. For a pathless PATCH assignment, use
the schema-qualified destination after `/Operations/*/value/`. Path segments use
`~0` for `~`, `~1` for `/` and `~2` for a literal `*`. The `*` segment traverses
array entries independently.

The host supplies a stable version for the agreed behavior. `RecordUse` receives
the qualified agreement and removed-member count, which lets the host audit
usage without retaining submitted values. Multiple agreements for the same
client, source, tenant, method and endpoint stop the host while it maps the
provider's endpoints. The exception names the client, method and endpoint.
Agreements registered with a scoped or transient lifetime that become ambiguous
only after that check fail closed with HTTP 503. For queued work, execution
rechecks the authenticated client, scope, revision and selected paths. A rule
change affecting one Bulk entry leaves independent entries eligible to execute.
The stored effective representation drives the SCIM resource, mappings, journal
and delivery. Signed SETs use their own validation path.

JSON recommends unique object member names. SCIM defines case-insensitive
attribute names and separate schemas, PATCH atomicity and Bulk operation
results. The explicit first/last policy is a Doka.Scim interoperability
agreement. [RFC 8259 section
4](https://www.rfc-editor.org/rfc/rfc8259#section-4), [RFC 7643 sections 2.1 and
3](https://www.rfc-editor.org/rfc/rfc7643#section-2.1), [RFC 7644 sections 3.5.2
and 3.7](https://www.rfc-editor.org/rfc/rfc7644#section-3.5.2).

For a Bulk PUT or PATCH addressed to `/Me`, qualify the path against the
resource type authorized for that subject. For example,
`/Operations/*/data/PUT/Users/displayName` permits the configured choice for a
bound User. A rule for Groups does not authorize the same duplicate on a User.
The audit counts each removed occurrence once.
