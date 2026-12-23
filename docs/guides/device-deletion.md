# Decide network access when a Device is deleted

> How it works: [Device and EndpointApp
> services](../architecture/device-services.md#device-deletion) shows in
> diagrams what a Device deletion triggers and how the outcome is recorded.

Deleting a SCIM Device removes the resource. The authenticated host decides what
happens to its contributions to network access. RFC 9944 section 8.2 recommends
evaluating local policy. An installation can keep independently authorized
access to a physical device. [RFC 9944, section
8.2](https://www.rfc-editor.org/rfc/rfc9944.html#section-8.2)

Register each policy against a trusted tenant, source, service, destination,
mapping identity and generation.

```csharp
var access = new ScimDeviceDeleteTarget(
    "tenant-a", "provisioner", "network-access", "site-a", "managed-device", 1);

services.AddScimDeviceDeletePolicy<ApplicationDb, DeviceAccessPolicy>(access);
services.AddKeyedScoped<IScimDeviceNetworkBackend, NetworkBackend>(access);
```

The constructor binds the standard `Device` resource type at `/Devices`.
For a custom collection such as `Sensor` at `/Sensors`, pass its registered
resource type to `ScimDeviceDeleteTarget.ForCollection` and register the
result with the policy and backend. A host serving both collections can
assign each its own policy. Inside the policy, `intent.Target.ResourceType`
and `intent.Target.ResourceEndpoint` identify the collection being deleted.

Implement `IScimDeviceDeletePolicy<ApplicationDb>.StageAsync` using the host's
authoritative ownership and binding records. The intent carries the Device ID,
resource revision and operation ID. The host can stage an owned contribution
removal and a durable evidence record in the current transaction. It then
returns `WithdrawnLocally` with that record's identifier and the exact binding
incarnation and revision. A qualified `NoFurtherEffect` decision also needs a
durable evidence record. A missing policy or decision is recorded as
`device-unassessed`.

For a second EF context sharing the physical transaction, register
`AddScimSharedDeviceDeletePolicy<TStore, TLocal, TPolicy>`. Configure the second
context with the supplied open connection. Doka.Scim enlists and saves it. Keep
independent network calls outside this transaction.

For an independent backend, return `RequiresBackend`. Doka.Scim commits the
journal reference and the pending withdrawal with the deletion. Run the existing
application delivery worker or resolve the `IScimDeliveryRegistration` in a
fresh service scope and call its dispatcher's `DispatchAsync`. The backend must
enforce current ownership and binding revision at its effect boundary. Return a
`ScimDeviceWithdrawalProof` for the precise obligation only after verifying the
effect. A null or mismatched receipt leaves the outcome unconfirmed. Enable
repeat after an unknown result only when the backend durably deduplicates the
message and fences stale writes.

An authorized journal reader can follow the decision and delivery references.
Authorized delivery inspection exposes state, attempt count and the backend
receipt identifier when confirmed. The SCIM DELETE response acknowledges the
committed resource deletion. Inspect the related receipt to establish the
separately executed effect.
