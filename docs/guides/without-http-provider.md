# Apply SCIM operations without the HTTP provider

The HTTP provider authorizes, parses and applies requests for an application.
An application, importer or service that calls the EF store or the protocol
package directly takes over the checks the provider would perform. This guide
lists what such a caller supplies.

A direct call with a `ScimProvisioningScope` the caller builds runs as no
channel. The store applies the read and write policies of that scope, but no
channel operations, field grants or ranks
([D-055](../decisions/D-055-resolve-concurrent-writers-by-a-configured-rank-per-field.md)).
A change advances the version of every channel
([D-056](../decisions/D-056-version-each-resource-per-channel.md)). Input that
should pass the rules of a channel runs through an adapter of that channel
instead. Use the [file channel](file-channel.md) for CSV and JSON records, the
[REST channel](rest-channel.md) or SCIM over HTTP
([D-057](../decisions/D-057-run-every-channel-through-one-scim-pipeline-without-http.md)).

## Create application users only through SCIM

An application can make SCIM the only way to create its users. Each new user
then has a SCIM User. Register an `IScimCreateMapping<TContext>` or an account
projection ([Link users of separate tenants to an application
account](account-links.md)) for the local account:

- A create mapping writes the account in the transaction that stores the User.
- An account projection creates an account only when the `ResolveAsync` of the
  host's binding returns an identity. For null, the User is stored and its link
  stays unbound. The account is written in the same transaction when the host
  applies the effects there. With `IScimDeferredAccountEffects`, that
  transaction stores only the order for the account, and the recipient applies
  it later.

When the mapping refuses the creation or fails, neither the User nor the account
is stored.

The host has these duties:

1. Route every path that creates users through a channel or the store. Examples
   are the registration page, the administration, imports and seed scripts.
2. Give the administration a channel or a scope of its own, with only the grants
   it needs.
3. Remove or block every other path, for example with database permissions on
   the account table.

The provider cannot block a path that does not use it. An insert into the
account table creates a local account without a SCIM User, and no check reports
it. The [limitations](../limitations.md#dokascim) name the writes to SCIM tables
that the provider does not see.

## Call PatchAsync on the EF store directly

When calling `PatchAsync` directly, pass the caller's read and write policies in
its provisioning scope. For example, selecting `emails[type eq "work"].value`
requires read access to `emails` and `emails.type` as well as permission to
modify the target. An unauthorized selector fails with SCIM status 403 before
the store evaluates it against the resource.

## Apply PATCH with a protected primary flag

When a custom multi-valued attribute has a never-returned Boolean
`primary` child, the EF store handles promotion within the resource
transaction. Standalone writers can use
`ScimPatchApplicator.ApplyWithProtectedPrimary` with a lookup scoped to
the same tenant, source, resource and revision. The lookup receives a JSON
pointer into the original resource, even when earlier PATCH operations have
moved an entry. Return the stored Boolean, false for a known absent flag,
or null when the value cannot be determined. Commit the public draft and
its protected assignments together.

## Apply PATCH to protected values

Use `ScimPatchApplicator.ApplyWithProtectedValues` when a PATCH can also edit
protected objects, select protected list entries, or compare a private child of
a visible entry. Supply the original JSON value for the requested pointer under
the same authorization and revision. For predicates on protected fields, supply
`canReadSelectorField` to check the caller's authority to compare each
referenced field on this specific resource. A field write grant alone does not
permit comparing its protected contents. Return null for a known absence and a
`JsonElement` of kind `Undefined` for unavailable state. Store each merged
private assignment in the protected channel, including any retained siblings.
Only the visible `Resource` is suitable for response projection. If the schema
has other required protected fields, supply `hasStoredWriteOnlyValue` for
presence checks against the same revision. An untouched secret need not be
opened to establish its presence.

## Read an asynchronous Bulk result directory

For an asynchronous Bulk result directory, call
`ScimCompletionDirectory.Read(linkset, directoryUri, transactionId)` to
validate the built-in result addresses. When an integration assigns
opaque addresses, pass its trusted `IReadOnlyDictionary<int, Uri>` as the
fourth argument. Obtain that mapping independently of the linkset being
checked. The returned dictionary contains the visible original indices,
including gaps when the caller can see only some results.

## Use the compact resource store

The compact `IScimResourceStore` methods return null for hidden nullable profile
fields. Their receipt includes the ID, resource type, creation and modification
times, and revision. If the caller lacks access to those required fields, a
lookup hides the resource by default. A compact create requires those grants
through the end of mapping or it rolls back.

When the scope supplies a service base, compact User and Group lookups check the
persisted source binding in the same transaction as the lookup. A changed base
or explicit reference endpoint catalog yields a SCIM 503. The caller retains
ownership of a transaction it supplied.

For a custom collection such as `Group` at `/Teams`, pass the mounted catalog to
the local operation with `scope.WithReferenceCatalog(catalog)`.
`CreateGroupAsync` and `GetGroupAsync` then use the same Group definition as
HTTP. An explicit source reference catalog takes precedence. The same rule
applies to User.

Use `IScimResourceService` with the specific type definition for separately
named resource types such as Employee. If Employee owns `/Users` and the source
has no User definition, the compact User methods return 503 before writing any
data.

## Search the EF store with entity tags

For a direct EF search, pass the representation discriminator in
`ScimIdentitySearchRequest.VersionVariant` when the caller uses representation
ETags. Each granted search snapshot then carries its selected `meta.version`. An
employee whose selected representation includes a manager display name has a
validator bound to that name.

Equality and inequality filters on a complete tag resolve each referenced
candidate in the search transaction, including for hosts that authorize managers
individually. Sorting, range comparisons and substring filters use the selected
representation tag inside the database before counting and paging.

When the projection permits a manager display name, supply
`ManagerDisplayTargets` on the search grant for these operations. An unavailable
target grant results in HTTP 503. A trusted service base on the scope supplies
`meta.location` for standard and custom endpoints. Direct callers that omit a
discriminator retain the quoted local revision.
