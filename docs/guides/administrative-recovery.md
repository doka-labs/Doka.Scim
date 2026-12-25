# Resume a detached link or a mapping generation

An application can resume a previously detached SCIM-to-account link or an
approved mapping generation through `EfScimManagementRecovery<TContext>`.
Resolve the service from the scope that owns the SCIM context. Supply the
tenant, source and actor established by the host. The registered recovery area
checks the actor's current administrative grant for the requested decision.

For an existing, detached account link, the following calls preview the current
impact, record approval and apply the decision. Persist the operation ID with
the administrative request so a worker can continue after a restart.

```csharp
var account = services.GetRequiredService<ScimAccountAdministration<AppDbContext>>();
var recovery = services.GetRequiredService<EfScimManagementRecovery<AppDbContext>>();
var link = await account.InspectAsync(scope, targetName, scimUserId, cancellationToken)
    ?? throw new InvalidOperationException("The selected link does not exist.");
var target = ScimAccountRecoveryTargets.ResumeLink(targetName, scimUserId, link);
var preview = await recovery.PreviewAsync(scope, target, cancellationToken);
```

Show the currently permitted `Grants`, `Effects`, `RequiredAdapters` and
`Blockers` before accepting the operator's approval. Configuration identifiers,
object keys and reason codes refer to trusted administrative records. Profile
values and credentials stay in their designated stores.

```csharp
await recovery.AcceptAsync(scope, new(operationId, "correct-detachment", [target]), cancellationToken);
var part = await recovery.AdvanceAsync(scope, operationId, target, cancellationToken);
```

For multiple targets, accept them together and call `AdvanceAsync` for each one.
The provider persists each target outcome in its own transaction. `ReadAsync`
lists the authorized targets and their progress. An accepted or blocked target
can be advanced again after its prerequisites change. Each call checks current
authority, expected revisions, configuration, target incarnation and the outcome
of prior effects. A pending projection is checked through its original receipt.
The adapter receives a stable per-target effect ID, so a receipt from a
different target of the same administrative operation cannot complete it. A
changed intent requires a new parent operation ID.

When concurrent workers advance the same target and a database lock conflict
rolls one transaction back, the losing caller checks its current authorization
again. If another worker has committed confirmation for that exact target, the
caller receives the recorded receipt. If confirmation is still pending, the
inventory conflict remains visible as 503. Reuse the operation ID and target
when resuming.

`HistoryAsync(scope, operationId, target, afterRevision, count,
cancellationToken)` returns the ordered, authorized transitions for that
decision. Pass -1 to include the original approval. Administrative progress
leaves the SCIM resource revision independent.

Custom areas implement `IScimRecoveryArea<TContext>` and register it in the
application's service collection. The preview uses a provider-owned transaction
that rolls back after observation. Stage local effects in the transaction passed
to `ApplyAsync`. External effects require a durable handoff and a receipt that
the recipient stores and fences, so that it refuses an earlier operation. A host
that compensates an irreversible effect implements
`IScimRecoveryCompensation<TContext>` and validates the specific remediation
capability and grant. Replacement provisioning binds the old incarnation and a
fresh, vacant target incarnation. Journal entries supply no automatic source for
deleted data.
