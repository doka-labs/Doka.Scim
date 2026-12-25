# Authorize searches

This guide supplies the grants that decide which resources and fields a search
may read. [Search](../reference/search.md) describes the resulting behavior. A
host without a search grant searches the whole inventory of the caller's tenant
and source.

## Limit the fields a caller may read

Apply `WithSchemaReadPolicy` and `WithReadPolicy` to the authenticated
`ScimProvisioningScope` to set the maximum data this caller may read. For
example, a source may see a user's login and have no access to the enterprise
extension.

In a `ScimSearchGrant`, add a `ScimSearchFieldProfile` for disjoint ID sets
whose users have narrower field visibility. The same field policy must govern
the individual GET.

For example, a missing grant on `displayName` omits this field from the resource
and excludes that object from requests filtering or sorting on it. SQL applies
this check before counts, ordering and pagination. Host-supplied alternative
views and count estimators receive the same field variants and must implement
their restrictions.

A resource whose visibility a policy denies answers HTTP 404 on GET, PUT, PATCH
and DELETE, exactly like an unknown one. With `discloseObjectDenial: true` on the
scope the answer is HTTP 403. [Resources the caller may not
read](../reference/errors.md#resources-the-caller-may-not-read)

## Allow filters on manager names

Enterprise User searches can filter and sort by `manager.displayName`. On the
employee search grant, set `ManagerDisplayTargets` to a set of User IDs in the
current tenant and source. The actor must be allowed to read the resource,
identity fields and display name of each. For example, `new
ScimManagerDisplayTargets([])` authorizes no targets and `new
ScimManagerDisplayTargets(null)` authorizes the entire User inventory. Use the
same authorization policy for individual target reads.

An omitted grant leaves the point-read callback available for returning manager
names. A filter or sort on the name needs the target set to apply that policy in
SQL before counting and paging. The provider rechecks the target grant before
releasing counts and cursor pages.

## Publish changed rights

Set a new nonsecret `PolicyRevision` whenever grants change. Hosts can revoke
all cursors of a trusted actor in a tenant/source via the scoped
`IScimCursorAuthorization.InvalidateAsync`. Call it for rights transitions
between searches, including account retirement or revoke-and-regrant.

The host must coordinate the revocation with publication of the new rights.
Restoring an old database backup requires the host to rotate the affected
authorization epochs before reopening access.

## Check the binding at startup

Before starting the listener, pass each configured search client's trusted
principal and the mounted resource catalog to `await
ScimSearchHosting.ValidateAsync(app.Services, principal, catalog,
cancellationToken)`. Use `InspectAsync` with the same arguments to obtain
feature IDs, states, reasons and remedies for an operator interface. Repeat the
check when those settings change. [Search
bindings](../reference/startup-checks.md#search-bindings) lists what the calls
check.
