# Register an authenticated subject through /Me

Supply an `IScimMeResolver` to authorize the authenticated principal for the
requested operation, tenant, source and SCIM resource type. On first
registration, return a `ScimMeBinding` with a null resource ID only when this
principal may create its subject. Set `SubjectKey` to a stable host-authorized
subject identifier when different principals or rotated credentials can act for
the same person. Its default is the authorized actor ID. The host resolves this
key from trusted identity data.

`AddScimResourceStore<TContext>()` registers `IScimSubjectCreationStore`. Within
an already authorized resolver, call `FindSubjectResourceIdAsync(scope,
subjectKey, resourceType, cancellationToken)` to read a previous registration.
Return that ID for an authorized read or modification. The provider records the
binding and resource in one transaction. Competing registrations for the same
subject in the same source and tenant can produce one creation. The losing
request receives the same 404 as a new POST on an already bound alias. Direct
collection POSTs retain their ordinary creation behavior.

A lookup returns only the resource ID. It requires read access to that ID. A
Device or EndpointApp registration also requires a current object read grant. A
subject registered in two provisioning sources can resolve to a different
resource in each. The lookup checks the requested Entra binding and reference
service configuration in the same transaction as the registration query. A
changed registered resource endpoint produces a configuration error.

Concurrent requests may submit the same user name. After a rolled-back create,
the store checks whether a competing request committed a binding for the same
subject to a different resource. That proof gives the losing registration HTTP
404. An unbound subject that requests a user name already held by another
subject receives the ordinary HTTP 409 uniqueness error.

The host can also return an existing SCIM resource it has bound independently,
including resources provisioned before introducing this table. Unlinking a local
account or forgetting an alias in the resolver retains the provider's
registration. A committed SCIM resource deletion releases its registration, and
the host can explicitly authorize a subsequent creation with a new SCIM ID.
Failed creates roll back the registration. Host-specific account updates can use
the existing transactional mapping contract. [SCIM subject alias, RFC 7644
section 3.11](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.11)

For an unbound `/Me`, `If-Match: *` fails and `If-None-Match: *` permits the
otherwise valid create. On `POST /Users` the collection is the existing request
target. Queued work retains its original subject and checks current authority
before writing. A custom resource service that supports `/Me` creation must
implement `IScimSubjectCreationStore` on the same service instance and provide
atomic creation and lookup. [HTTP preconditions, RFC 9110 section
13](https://www.rfc-editor.org/rfc/rfc9110.html#section-13)

A Bulk operation can use `"path":"/Me"` with PATCH, PUT or DELETE for an
existing subject. The provider resolves the alias for that operation. For
example, a successful embedded PATCH of a user's display name returns the
permanent user URI in the part's `location`. The usual field grants and the
per-operation `version` precondition apply. A queued operation retains the
original resource and subject key. If the binding moves before execution, that
part fails and the new account receives no change.

## Set the grants of the alias and the resource

Bind a self-service identity to its specific resource in the trusted tenant and
source. Apply the same object and field grants on the permanent resource URL as
on the alias.

A directory client can have write access to `active` while the user can update
`displayName`. A separately authorized delegate may have read access to that
name. Return no subject binding for a provisioning client that has no associated
profile.

[The /Me alias](../reference/me-alias.md) describes the binding checks and
permanent redirects.
