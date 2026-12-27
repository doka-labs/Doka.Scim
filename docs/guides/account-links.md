# Link users of separate tenants to an application account

> How it works: [Accounts, imports and file
> channels](../architecture/accounts-and-file-channels.md#from-source-users-to-a-local-account)
> shows in diagrams how source Users become one local account and how the status
> is derived. It also shows which states a link passes through.

The directory User and its local account have separate identities. The User
belongs to a tenant and a source inventory. The target account has a host key
and an incarnation identifying this particular account. A host that recycles
login names must still distinguish the old account from the new one. Use the
host binding to resolve or create an authorized target.

All channels of one tenant write one SCIM User per person
([D-054](../decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md)).
An account therefore holds at most one live link per tenant. A link that would
join a second User of the same tenant to an account fails with 409 and names the
linked user. This holds for `LinkAsync`, for the host binding and for every
other path that links. Account links join Users of separate inventories, such as
the same person in tenant 1 and tenant 2. Each tenant retains its own User,
rights contributions and journal.

## Configure the tenants of an account

The account policy names the home tenant, which keeps the account records,
and the further tenants whose Users link to the same accounts:

```csharp
services.AddScimAccountProjection<ApplicationContext, ApplicationAccountHost>(
    new ScimAccountPolicy(
        "tenant-1",
        "accounts",
        1,
        "scim",
        [
            new ScimGroupRight("scim", readersOfTenant1, "readers", "reader"),
            new ScimGroupRight("scim", readersOfTenant2, "readers", "reader", Tenant: "tenant-2"),
        ])
    {
        LinkedTenants = ["tenant-2"],
    });
```

A group mapping names the tenant of its group; without a tenant it belongs to
the home tenant. A tenant reaches the accounts of one target through one policy.
The start fails when a tenant appears in two policies of a target. It also fails
when a group mapping or a takeover inventory names a tenant the policy does not
cover. The leading source is a source name. A link of any covered tenant with
that source leads the status, and an account accepts one live leader at a time.
A second one fails with 409. When several tenants use the same source name for
one account, set `LeadingTenant` to the tenant that leads. The status then never
depends on which tenant wrote first.

### Change the rules

The rules of a generation are fixed. The account and each link store a
fingerprint of the policy. A write under changed rules and an unchanged
generation fails with "Account rules changed without an authorized new
generation.", and nothing is stored. A rule that is missing by mistake therefore
cannot withdraw a right. Give the changed policy the next generation, preview
the accounts and reconcile them. `Retention` is not part of the fingerprint. The
fingerprint covers whether `HandoverStatus`, `AggregateStatus` and
`AggregateRights` are set, not their code; the host versions their code through
the generation.

`WithdrawnRights` decides what a new generation does with rights whose group
mapping it removes or narrows:

| Value | Effect |
| --- | --- |
| `Withdraw` (default) | The rights are withdrawn. |
| `Keep` | Existing contributions stay while the User remains a member and the link is live. New members receive nothing. |
| `Transfer` | The provider share is withdrawn and handed to the application through `IScimAccountOwnershipHost.TransferRightsAsync`. |

## Take an account over

When a person moves from one tenant to another, the new tenant creates a
new SCIM User. A configured takeover links that User to the existing
account and ends the link of the previous User in the same operation:

```csharp
new ScimAccountPolicy("tenant-1", "accounts", 1, "scim", rights)
{
    LinkedTenants = ["tenant-2"],
    Takeover = new ScimAccountTakeover(
        new ScimFilterPath(null, "externalId", null),
        [new ScimAccountInventory("tenant-2", "scim"), new ScimAccountInventory("tenant-1", "scim")]),
}
```

The takeover needs no host code. It runs when a User that was never linked
is written:

- The key attribute of the new User resolves through the normal search
  with `eq` in each listed inventory. The new User itself does not count.
- One match whose link is live hands its account over. The new User is linked to
  that account, the old link ends as detached and its rights contributions are
  withdrawn. The account is projected once, so the host never sees a state in
  between without a source. A status leader of the new tenant takes over the
  status.
- No match, or a match without a live link, leaves the User to the host
  binding.
- Several matches fail the write with 409, and nothing is linked.

The takeover works across tenants and within one tenant. Within one tenant it
serves a User that the identity provider created again with a new SCIM id while
the previous User still exists. Identity providers deactivate a User before they
delete it: Microsoft Entra sends `active` false on soft deletion and
unassignment and deletes only after 30 days ([how provisioning
works](https://learn.microsoft.com/en-us/entra/identity/app-provisioning/how-provisioning-works)).
Okta deactivates Users and sends no DELETE for them ([Okta SCIM 2.0
guide](https://developer.okta.com/docs/api/openapi/okta-scim/guides/scim-20)).
After a hard DELETE the previous User has no live link and no search match; link
the account again with `LinkAsync`.

A takeover is not the loss of the leading link. The new link continues it, and
the account keeps its desired status; the lost-leader default does not apply. A
status override set from a linked tenant expires in the inventory that set it.
The application keeps its account id; no user id has to be exchanged in
application data. The ended link stays detached and does not link again
automatically, unless the host sets `AutomaticallyRelink`; see [Detach, delete
and resume](#detach-delete-and-resume). The [account
sample](../../samples/Doka.Scim.Accounts/README.md#hand-an-account-to-another-tenant)
configures a takeover between two tenants.

## Derive status and rights

Configure the leading status source in `ScimAccountPolicy`. For a new account
without an `active` value the initial default is inactive. Linking an existing
account in the same situation preserves its existing administrative status.
Removing an explicit `active` keeps the last desired status. Loss of the leading
link deactivates the status managed by that link. Each default has an option in
`ScimAccountPolicy`:

| Situation | Option | Default |
| --- | --- | --- |
| New account, leader without `active` | `NewAccountActive` | inactive |
| Existing account, leader without `active` | `ExistingAccountActive` | keeps its status |
| Leader removes `active` | `RemovedActiveStatus` | keeps the last status |
| Leading link ends | `LostLeaderStatus` | inactive |
| Status management ends | `HandoverStatus` | hands over the last status |
| Several sources decide together | `AggregateStatus` | not used |

`InspectAsync` names the rule behind the desired status in `DesiredOrigin`, with
the source revision and generation that caused it. The account event of the
change carries the same origin.

A security lock reported by the host takes precedence over a requested
activation. A local status override affects the target even when the source
subsequently changes. Use `SetStatusOverrideAsync` with the expected target
revision to set or release the override. An override may have an explicit
expiry. After release the projection uses the current desired state and the
current lock. The SCIM User retains the values supplied by the provisioning
source throughout. This code blocks an account for one day:

```csharp
var account = services.GetRequiredService<ScimAccountAdministration<ApplicationContext>>();
var link = await account.InspectAsync(scope, "accounts", scimUserId, cancellationToken);
if (link is { Account: { } identity, TargetRevision: { } revision })
{
    await account.SetStatusOverrideAsync(
        scope,
        "accounts",
        identity,
        value: false,
        expectedTargetRevision: revision,
        expires: DateTimeOffset.UtcNow.AddDays(1),
        cancellationToken);
}
```

A null `value` releases the override. Only a set override may have an expiry.

Register rights by stable source, group ID and mapping ID. Direct membership
contributes by default. A rule with `IncludeIndirect` also contributes for a
reachable nested membership. Removing one group or source withdraws only that
owner's contribution. Grant the union of eligible contributions and preserve
independently assigned application rights. The sample host manages its own
provider-right records for this purpose.

The host can withhold rights of one account while it reads its state. Return the
names in `SuppressProviderRights` of `ScimLocalAccount`, or set
`SuppressAllProviderRights` for all of them. For example, an application holds
back the approver right of an account until a training is completed. The
projection then withdraws these rights, keeps their contributions, and leaves
rights of the application untouched. Once the host no longer returns them, the
next change of the account or `ReconcileAsync` grants them again.

When a source sends `active: false`,
its contributions pause by default. If `active` later disappears, an existing
pause persists. A source that never declared `active` can still contribute its
approved rights. `PauseReason` of `InspectAsync` separates these cases: the
source is inactive, its pause was retained, or the policy does not include a
source without a status. A pause of the last kind ends as soon as a new
generation includes such sources.

`AggregateRights` replaces the union of the contributions, for example when a
right needs two sources. The rule may return only rights that a contribution
carries. It never touches rights that the application granted itself.

The library knows only the nesting of SCIM groups inside one inventory. It does
not know whether a local group or right of the application includes another one.
If your application has such an inheritance, express it in your own account
contract or map every resulting right explicitly.

For example, suppose Readers contains Team A and Team B, and the same user
belongs to both teams. A transitive rule for Readers contributes its right once.
Deleting Team A keeps that contribution through Team B. Deleting Team B
withdraws it if the user has no remaining path to Readers. Other eligible
contributions and locally assigned rights still apply. The [MariaDB account
example](../../samples/Doka.Scim.Accounts/README.md#decide-what-the-application-owns)
shows how to select the rule when registering the service.

Groups may contain each other in a cycle. A transitive rule then still
contributes its right once per group the user reaches, however many paths lead
there. The right ends when the last path from the user into the cycle ends.

If that user also joins Readers directly, the atomic mapping receives a
new target revision. Its `Contributions` identifies the Readers grant as
direct. Removing just the direct membership changes that contribution back
to indirect. In both operations the reader right remains effective, so
`AddProviderRights` and `RemoveProviderRights` are empty. Use the projection's
`OperationId` to correlate the account event with the group and user journal
entries. The event records the actor, reason and target revision.

When an atomic account mapping throws while applying a group change, the
provider rolls back the database transaction. This includes membership edges,
resource revisions, journal entries and transactional account effects. If the
host retries that operation, dispose the failed scope and resolve the store from
a fresh scope with a new DbContext. A context that was already tracking entities
when the failed operation began rejects further SCIM writes after host mapping
started. This rollback covers effects enlisted in the same transaction.

Concurrent group writes from separate tenants can contend on one linked account.
One write wins; this is a deliberate limit
([D-054](../decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md)).
The other write is rolled back, and the store reports SCIM status 503 "The
provisioning inventory is busy." This applies whether the database ended it as a
deadlock victim, a serialization failure or a stale account version. For a retry
of the affected group replacement, use a fresh context and reapply the original
version precondition if supplied. The competing source may already have
committed its contribution. The account mapping recomputes the target rights
from the current contributions.

### Protect local rights and local status

The host owns the proof that SCIM granted a right. A host that cannot prove it
throws a `ScimProtocolException` with status 409 in `ApplyAsync`. The write is
rolled back, and the client sees the conflict; the membership and the right
stay.

Other parts of the application may grant rights or lock accounts while SCIM
writes. They must take part in the same concurrency protection. Store local and
provider grants as separate rows, and give the account row a concurrency token
that every writer advances. A write path that does not take part is neither
detected nor protected by the provider. An override protects a value only when
it is set through `SetStatusOverrideAsync`, `SetProfileOverrideAsync` or the
state the host returns from `ReadAsync`.

A separate recipient holds its own locks and overrides. It checks them in the
transaction that applies a message, because they can change after the message was
queued.

## Assign profile ownership and local edits

Register a compiled profile against the home tenant, target and numeric
generation of the account projection. For example, the directory source of one
tenant owns the name while the finance source of a linked tenant owns the cost
center.

```csharp
var fields = new ScimProfileMap<ApplicationAccount>(ScimIdentityResourceTypes.User, "profile", "3")
    .Text("displayName", account => account.Name)
    .Text("urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:costCenter", account => account.CostCenter)
    .Compile();
var profile = new ScimManagedProfile<ApplicationAccount>("tenant-a", "application", 3, fields,
    [new("Name", ["directory"]), new("CostCenter", ["finance"])]);
services.AddScimManagedProfile<ApplicationDbContext, ApplicationAccount>(profile);
```

When a customer extension contains a list of contacts, a local profile can
select one child property across the list. For a registered User type with the
extension below, this mapping copies the labels to the application's display
string.

```csharp
var fields = new ScimProfileMap<ApplicationAccount>(customerUserType, "contact-labels", "1")
    .ConvertValues<string, string?>(
        "urn:example:params:scim:schemas:extension:contacts:2.0:User:contacts.label",
        account => account.ContactLabels,
        labels => string.Join(", ", labels))
    .Compile();
```

The provider checks the declared input element type against the SCIM child type
and cardinality during configuration. For example, a text label can feed a
string converter, and a multi-valued integer child can feed an array per
contact. A value-dependent conversion, such as parsing a GUID from text, can
still fail when the record arrives.

The converter receives the assigned labels in resource order, including
duplicates. Sibling properties such as a private note stay outside its input.
Removing the last assigned label applies the mapping's removal policy. Set
`keepOnRemoval: true` to preserve the local value in that case.

Declare one ownership rule per destination in a managed profile. An empty source
list gives the local application ownership. An omitted rule fails configuration
and names the affected mapping and destination. To withdraw a profile, register
an empty projection and empty ownership list in the authorized new generation.

Host startup validates the complete registration set for each SCIM DbContext.
Register one account integration for a tenant and target, and optionally one
managed profile with the same generation. Either registration can come first.
The same target name can be reused in another tenant or DbContext. A startup
error identifies the configured context, tenant, target and conflicting
registration. Runtime host authorization and data-dependent validation still run
for each operation.

The account host applies each supplied field effect inside its existing
`ApplyAsync` callback. Use `fields.ApplyEffect(account, change, restoreLocal)`
for a typed assignment. The `restoreLocal` callback reads the application's
current administrative baseline for that destination. A field release preserves
the existing target value. A host that needs to clear a released field
explicitly configures `ClearOnRelease` and verifies current ownership under the
target transaction. The simple `AddScimProfileMapping` and
`AddScimSharedProfileMapping` APIs are also available when the application
already manages its own ownership and reconciliation. Register one writer for
each target field.

Each managed field retains its provider-desired value, local override, owner
contributions, source and link revisions, and mapping generation. A different
source can update its own SCIM User without changing an owned destination. An
empty source set declares a locally owned destination. Several allowed sources
for a field require an explicit deterministic resolver returning both the value
and the indexes of the inputs used. Two eligible links for a single-owner rule
produce a conflict before a target change. For collections use `Convert` and map
a property bounded to the released subset. SCIM and the application can maintain
different items of one collection. In that case, merge the released subset by
stable item identity in the transactional host ApplyAsync callback and retain
application-owned entries.

Use `InspectProfileAsync` under a field-specific host grant to inspect a value
and its provenance. Use `SetProfileOverrideAsync` with the expected account
revision to change the application-side value. A set override can carry JSON
null, an empty string, zero or an empty array. Passing
`default(ScimLocalOverride<JsonElement>)` instead clears the override. Removing
it projects the current source value while the provider owns the field, or asks
the application to restore its current local baseline after release. These
actions leave the SCIM resource and its ETag intact.

This code sets a local display name; `nameRevision` is the target revision that
`InspectAsync` returned:

```csharp
await account.SetProfileOverrideAsync(
    scope,
    "accounts",
    identity,
    "displayName",
    new ScimLocalOverride<JsonElement>(true, JsonSerializer.SerializeToElement("Robin")),
    nameRevision,
    cancellationToken);
```

With `keepOnRemoval: true`, a managed field keeps the last authorized desired
value for its current mapping generation and contributing source links. For
example, if HR supplied Alice, a local administrator overrode it with Robin, and
HR subsequently removed the name, releasing the override reveals Alice. If HR
never supplied a name, the host restores its independently maintained local
baseline through `ApplyEffect`. A separate recipient checks its own current
local override in its application transaction. The SCIM resource continues to
reflect the source's removal. Changing ownership requires computation from the
newly authorized sources.

`InspectProfileAsync` identifies the current management action's mapping and
generation. Each recorded origin can also identify the mapping and generation
that produced the contribution and its source resource revision. On release the
two generations can differ. A recipient receives provenance only under the
host's disclosure rules.

For a new generation, register the proposed rules, preview a linked account with
`PreviewAsync`, then use `ScimAccountRecoveryTargets.Reconcile` with the
authorized recovery coordinator. The preview lists affected destination names.
`PendingGenerationAsync` supplies bounded batches of existing accounts. Removing
a field or detaching its owner ends its maintenance while retaining the current
local value by default. Keep an explicit empty profile when withdrawing the
entire mapping. To resume, register a new generation and run the same recovery
against today's linked source values.

The same account pipeline supports a shared context, two contexts sharing one
database transaction, and independent delivery. Independent delivery carries
recipient-specific field effects and opaque link fences on the ordered account
stream. Full origin metadata requires explicit release. The recipient checks
current field ownership, account incarnation, local overrides and field
generation before applying actions. An assignment that still waits when its link
ends is left out of the delivery, so it cannot overwrite the value the
application keeps. The same applies when the retention has already removed the
released field. A confirmed management transition requires target evidence.
Source SCIM clients cannot read application overrides or fields contributed by
another source through the original SCIM User.

Trusted host monitoring can call `ReadBacklogAsync` when the dispatcher returned
by `IScimDeliveryRegistration.Resolve` implements
`IScimDeliveryBacklogInspector`. Each sample counts pending, claimed, blocked
and unknown messages on that registered pipeline across mapping generations. It
also reports attempts on those open messages and elapsed time since the oldest
was created. An empty pipeline has zero counts and no oldest age. Attempts
decrease as messages close, so export this value as a gauge. Use bounded
host-defined monitoring labels and keep this inspection inside the host.

### Withdraw a mapping

To withdraw every right of a mapping, register the next generation without group
rights. Then bring each account to that generation:

```csharp
new ScimAccountPolicy("tenant-1", "accounts", 2, "scim", [])
```

```csharp
var pending = await account.PendingGenerationAsync(scope, "accounts", 100, cancellationToken);
foreach (var identity in pending)
{
    var preview = await account.PreviewAsync(scope, "accounts", identity, cancellationToken);
    var target = ScimAccountRecoveryTargets.Reconcile("accounts", preview);
    // Show the preview to an operator before the recovery accepts the target.
}
```

[Resume a detached link or a mapping generation](administrative-recovery.md)
shows how the recovery accepts and advances the target. `WithdrawnRights`
decides what happens to the withdrawn rights; see [Change the
rules](#change-the-rules).

## Detach, delete and resume

`DetachAsync` identifies the source User and checks the expected link revision
and host grant. The previous contributions of that link are withdrawn by
default. Existing local profile values and lifecycle markers are preserved, and
that link stops maintaining those fields. A subsequent source update must
respect the detach decision. An authorized host can explicitly link the same
account incarnation again and reconcile from the current source.

A SCIM DELETE removes the source resource. The default retains the host account.
Hosts can signal a lifecycle transition, for example setting a local
`DeletedAt`, through the policy and target adapter. A host that chooses physical
deletion must establish ownership and dependencies at the same concurrency
boundary. A competing grant from another source or a local account owner matters
to this decision.

`DetachMarker` lets a pure detach signal the marker, for every detach or only for
the last live link. `TransferWithdrawnRightsOnDetach` hands the withdrawn rights
to the application instead of removing them. With `AutomaticallyRelink`, the
next source write that changes a detached User links it again. A write without a
change stores nothing and links nothing.

With a separate recipient, a marker or a requested deletion can still wait in the
outbox when the account gains a new link. The provider then takes the order out
of the waiting message. If the deletion may already run at the recipient, the
link fails with 409 until its outcome is known. A marker that already left
the outbox cannot be recalled; the recipient decides whether it keeps it.

The [account quickstart](../../samples/Doka.Scim.Accounts/README.md) shows the
host registration and transaction. The [account projection
tests](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Accounts/ScimAccountProjectionSpecification.cs)
exercise links of two tenants, takeovers and overrides. The [recovery
guide](administrative-recovery.md) explains how to preview and resume a specific
versioned decision.

Changing a field owner, selected source attribute, resolver configuration or
clear-on-release rule requires a new generation. The persisted field verifies
the mapping configuration fingerprint before applying another effect. The host
also versions the implementation of opaque converters and resolvers through the
projection generation. For an explicit clear on release the target must retain
its typed destination setter through reconciliation.

### Delete a source user

A host handling a SCIM DELETE receives the trusted tenant and source in its
scope. The account projection's `DeletionOrigin` carries the deleted source User
id. The projection's `Changed` timestamp and `OperationId` match the committed
resource journal. A configured marker handler can store that timestamp in its
own nullable UTC `DeletedAt` field and the operation id alongside it. The
handler decides whether its existing marker can change. The default leaves the
marker untouched.

For a separate target, the delivery carries the committed timestamp and
operation identity. Set `ScimAccountPolicy.ReleaseDeletionOriginToTarget` only
for a target authorized to receive the deleted source and User id. Rights
contribution provenance has its own independent release setting. A remaining
link always prevents the physical deletion callback. For the final link, the
explicitly configured ownership adapter must establish current ownership and
dependency safety in the deletion transaction. All relevant application writers
must share that conflict protection. A restrictive foreign key can protect a
dependent local table against a concurrent delete. A false ownership result
rejects the atomic operation. The adapter can approve a deletion before it can
see a dependent row that another writer has just committed. The database then
refuses the deletion. A committed row can reference the staged account through a
restricting foreign key of the host model. The store then reports the same
conflict as for a false ownership result. Any other database failure stays a
database failure.

The same protection covers an `IScimResourceMapping<TContext>` that removes an
object of the application together with its SCIM resource. For example, a mapping
removes the role of a deleted Group while the application has added a local
member to that role. A restricting foreign key refuses the removal. The store
rolls back the DELETE, keeps the Group and answers HTTP 409. Map such a
relation as restricting; a cascading one removes the local members.

## Retain and erase account data

The provider keeps the links of deleted Users, the account events with their
actor and operation, and the values of released profile fields. It removes none
of them on its own. Set the periods your deletion concept requires:

```csharp
new ScimAccountPolicy("tenant-1", "accounts", 1, "scim", rights)
{
    Retention = new ScimAccountRetention
    {
        EndedLinks = TimeSpan.FromDays(90),
        Events = TimeSpan.FromDays(365),
        ReleasedProfileFields = TimeSpan.FromDays(90),
    },
}
```

A period that is not set keeps its rows. The hosted account maintenance removes
due rows in batches; an application without the HTTP host calls
`IScimAccountDataMaintenance.PurgeDueAsync`. A live link, the detach decision of
an existing User and a field with a local override never expire.

To erase the data of one person earlier, use the administration. Both calls need
their own host authorization:

- `EraseLinkAsync` (`erase-link`) removes the link of one deleted User.
- `EraseAccountAsync` (`erase-account`) removes the ended links, profile fields,
  events and the record of an account without a live link. It works in batches;
  repeat it with the same revision until `Completed` is true.

Neither call changes the application account, the [resource
journal](../reference/change-journal.md) or messages in the outbox. The host
anonymizes its own account and erases the journal separately. Wait until the
last message is confirmed; its values leave the outbox after `PayloadRetention`.
After the erasure the provider no longer knows the account incarnation. Give a
later account of the same person a new incarnation.

## Map a manager's display name

A profile can map the Enterprise User path `manager.displayName` to a local
field. It can also select the display name inside a converter for the complete
`manager` object. Register `IScimProfileManagerAccess` to authorize the
relationship for that application mapping. Its callback identifies the actor,
tenant, source, employee, referenced manager and the receiving mapping ID and
generation. For managed accounts it also identifies the application target, its
generation and the exact local account incarnation. Give lightweight mapping
registrations distinct mapping identities when their recipients require
different permissions. Grant access only when the mapping may read that
employee's relationship and that manager's display name. Mapping just
`manager.value` does not require the display-name lookup.

The provider resolves a local manager ID or a local `$ref` within the employee's
source. An employee write can update the application field. After a separate
change to the manager, a managed profile can refresh its dependent employee
through account reconciliation. The original SCIM relationship and the
application's derived display string have separate lifecycles.

## Contribute from registered resource types

A resource registered as `Employee` with the SCIM User base schema can
contribute group rights through its account link. Direct and inherited
contributions follow the same rules as for a resource registered as `User`. A
managed profile selects the exact registered resource type passed to
`ScimProfileMap`. For example, a User of one tenant and an Employee of a linked
tenant can share one local account. A User profile then reads only the User's
display name, in either arrival order. The exact endpoint path also participates
in this check. A source using /users cannot contribute to a profile registered
for /Users, even when both use the same type name.

Changing the registered source type or endpoint of a managed profile requires an
authorized new mapping generation. This applies even when both types use the
same schema and fields. The same applies when changing the treatment of a
removed attribute or adding or removing a local override callback. The host
versions changes inside a callback by advancing the projection generation.

## Advance an unbound source user to an approved mapping generation

When a resolver found no account, the source link records its generation but
has no local account id. For each authorized tenant, source and mapping target,
call `PendingUnboundGenerationAsync(scope, target, count, cancellationToken)`.
The host authorizes the `list-pending-unbound` operation. Each returned item
identifies the user, old and proposed generations, and the observed source
and link revisions.

Pass an approved item to `ReconcileUnboundAsync(scope, item, cancellationToken)`.
The host authorizes `reconcile-unbound` and, if its resolver returns a candidate,
also authorizes `link` for that specific account. A successful match uses the
current source profile and memberships. An unmatched user advances and remains
unbound. An explicit detachment keeps its suppression of automatic relinking
unless the approved mapping explicitly permits it.

After a restart, enumerate pending items again. A successful transaction removes
its item from this inventory. A stale revision yields HTTP-equivalent 412 and
requires a fresh observation. Deleted source users leave this inventory. Links
that already retain a local account id follow the per-account reconciliation
path. For a separately delivered projection, the receiver's acknowledgement
establishes delivery under the normal outbox contract.

For the first activation of a newly registered target, the operator instead
calls `PendingActivationAsync` and passes each approved item to `ActivateAsync`.
This inventory selects live users with no link for the exact target. Its
operations require `list-pending-activation` and `activate-mapping`;
a resolved account also requires its own `link` authorization. Configuration
registration alone leaves existing users untouched. A link created by another
operation invalidates its activation item, including when that link has since
been detached. The source revision and registered mapping generation must
still match. Re-enumerating after an interruption returns only remaining work.
