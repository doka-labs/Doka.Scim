# Telemetry

This reference lists the .NET metrics and activities the provider publishes. A
host subscribes to them with its own listener or exporter.

## Metrics

The meter is `Doka.EntityFrameworkCore.Scim`.

| Instrument | Kind | Meaning | Tag |
| --- | --- | --- | --- |
| `doka.scim.search.duration` | Histogram, seconds | Elapsed time per relational search attempt, including authorization checks, query execution and materialization. Failed and cancelled attempts are included. | `scim.search.scope`: `collection` or `root` |
| `doka.scim.store.conflicts` | Counter | Store units rolled back because a concurrent unit changed what they decided on. | `scim.conflict.kind`: `serialization` or `stale_token` |
| `doka.scim.store.repeats` | Counter | Units the provider runs again after such a conflict. | `scim.unit`: `mutation` or `observation` |

A host retrying strategy repeats units itself, so the provider then counts no
repeats.

## Traces

The activity sources are `Doka.EntityFrameworkCore.Scim` and
`Doka.AspNetCore.Scim`, which OpenTelemetry subscribes to with `AddSource`.

The store records each unit as `scim.store.unit` and each search as
`scim.store.search`. A unit is tagged with `scim.resource_type` where a resource
type applies and carries an error status when it fails.

Work a request hands over continues that request's trace: the provider stores
the W3C trace context with delivery messages, security event deliveries and
accepted asynchronous operations. It records `scim.delivery.deliver`,
`scim.set.push` and `scim.async.execute` as children of the request. A request
continues its caller's trace when the host also traces incoming and outgoing
HTTP.

Tags never carry tenants, sources, identifiers or values. [W3C Trace
Context](https://www.w3.org/TR/trace-context/)
