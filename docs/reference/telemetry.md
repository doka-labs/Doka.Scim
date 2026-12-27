# Telemetry

This reference lists the .NET metrics and activities the provider publishes. A
host subscribes to them with its own listener or exporter.

## Metrics

### Store

The meter is `Doka.EntityFrameworkCore.Scim`.

| Instrument | Kind | Meaning | Tag |
| --- | --- | --- | --- |
| `doka.scim.search.duration` | Histogram, seconds | Elapsed time per relational search attempt, including authorization checks, query execution and materialization. Failed and cancelled attempts are included. | `scim.search.scope`: `collection` or `root` |
| `doka.scim.store.conflicts` | Counter | Store units, reads and cleanup statements rolled back because of a concurrent one. | `scim.conflict.kind`: `serialization` or `stale_token` |
| `doka.scim.store.repeats` | Counter | Units, reads and cleanup statements the provider runs again after such a conflict. | `scim.unit`: `mutation`, `observation`, `read` or `cleanup` |

A host retrying strategy repeats units itself, so the provider then counts no
repeats.

### Admission

The meter is `Doka.Scim.Protocol`. Every instrument carries the tag
`scim.admission.use` with the value `request`, `worker` or `serial_reservation`.

| Instrument | Kind | Meaning |
| --- | --- | --- |
| `doka.scim.admission.wait.duration` | Histogram, seconds | Time from the request for a permit to its outcome, also when the permit is granted at once. |
| `doka.scim.admission.active.duration` | Histogram, seconds | Time a permit was held until its work ended. |
| `doka.scim.admission.unreturned` | Counter | Permits whose work ended but whose return the coordination store did not record. |

The tag `scim.admission.outcome` of the wait duration tells how the request for
a permit ended:

| Value | Meaning |
| --- | --- |
| `granted` | The permit was granted. |
| `occupied` | The budget was full and the caller did not wait. |
| `queue_full` | The budget and its queue were full. |
| `expired` | The maximum wait elapsed. |
| `cancelled` | The caller cancelled the wait. |
| `refused` | The coordinator answered with another protocol error, such as lost updates of the shared row. |
| `failed` | The coordinator failed. |

### Requests and deliveries

The provider publishes no metric of its own for these two:

- ASP.NET Core measures the duration and the errors of SCIM requests. Subscribe
  to its meter `Microsoft.AspNetCore.Hosting` and read
  `http.server.request.duration`. The tags `http.route`,
  `http.response.status_code` and `error.type` separate the SCIM routes and their
  errors. See the [built-in metrics of
  ASP.NET Core](https://learn.microsoft.com/en-us/aspnet/core/log-mon/metrics/built-in).
- The store reports open deliveries on request. A host reads
  `ReadBacklogAsync` for waiting, blocked and unknown messages and
  `ReadCleanupBacklogAsync` for finished records that are due. Export the values
  as gauges. [Assign profile ownership and local
  edits](../guides/account-links.md#assign-profile-ownership-and-local-edits)
  explains how to read the dispatcher and how to label the samples.

## Operating states

A monitoring check separates three states, because each one needs another
reaction:

| State | Source | Reaction when it fails |
| --- | --- | --- |
| Store: the database answers | Opening a connection with the SCIM context | Take the instance out of traffic until the database answers. |
| Schema: every migration is applied and none is unknown | `GetMigrations` and `GetAppliedMigrationsAsync` of EF Core | Do not start the instance; apply the migration or the matching version. |
| Delivery: no message is blocked or unknown, and the oldest message is young enough | `IScimDeliveryBacklogInspector.ReadBacklogAsync` | Keep serving requests and alert an operator, as [Target delivery is blocked](../runbooks/deployment-and-recovery.md#target-delivery-is-blocked) describes. |

A readiness check covers only store and schema. A blocked target must not stop
the provider, because writes still succeed and wait for the target. The
[reference host](../../samples/Doka.Scim.ReferenceHost/README.md) checks store
and schema this way. The host chooses the age that raises an alert.

## Traces

The activity sources are `Doka.EntityFrameworkCore.Scim` and
`Doka.AspNetCore.Scim`, which OpenTelemetry subscribes to with `AddSource`.

The store records each unit as `scim.store.unit` and each search as
`scim.store.search`. A unit is tagged with `scim.resource_type` where a resource
type applies and carries an error status when it fails.

Work a request hands over continues that request's trace. The provider stores
the W3C trace context with delivery messages, security event deliveries and
accepted asynchronous operations. It records `scim.delivery.deliver`,
`scim.set.push` and `scim.async.execute` as children of the request. A request
continues its caller's trace when the host also traces incoming and outgoing
HTTP.

Tags never carry tenants, sources, identifiers or values. [W3C Trace
Context](https://www.w3.org/TR/trace-context/)

## Log events of target deliveries

| Event | Level | Meaning | Identifiers |
| --- | --- | --- | --- |
| 1101 | Warning | A delivery is blocked or its outcome is unknown. | message, operation, target, mapping |
| 1102 | Error | A pass of the delivery worker failed. | message and operation if one was claimed, target, mapping |
| 1120 | Warning | The incident sink did not accept a notice; it is repeated. | notice, revision, incident, message, target, mapping |
| 1121 | Error | The cleanup of finished delivery records failed; deliveries continue. | part, target, mapping, error type |

[Deployment and recovery](../runbooks/deployment-and-recovery.md#routing-table)
names the steps for each event.
