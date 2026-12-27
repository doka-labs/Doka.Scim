# Device and EndpointApp services

RFC 9944 provisions Devices and EndpointApps. The credentials they carry are
used elsewhere. Control and telemetry services authenticate EndpointApps. An FDO
owner process takes over vouchers, and the network learns when a Device is gone.
This page explains how the provider supports these services. The decisions
behind it are
[D-025](../decisions/D-025-read-ambiguous-rfc-9944-device-attribute-rules.md)
(attribute readings),
[D-026](../decisions/D-026-bind-device-service-access-to-one-authorized-enrollment.md)
(service access) and
[D-045](../decisions/D-045-trigger-host-network-policy-on-device-deletion-and-keep-device-logs-minimal.md)
(deletion). The guides [Admit EndpointApps at control and telemetry
services](../guides/endpoint-services.md) and [Decide network access when a
Device is deleted](../guides/device-deletion.md) show the setup.

## Admit an EndpointApp connection

A control or telemetry service asks the provider whether a connecting peer may
use a permission. The peer is built from the TLS connection, or from a TLS
terminator the service trusts.

```mermaid
flowchart TB
    accTitle: Admission of an EndpointApp connection
    accDescr: The host policy selects the bindings of a peer. Each binding is authenticated by token, certificate, both or the host authenticator. The permission and the unchanged revision decide whether the connection is admitted once.
    peer(["Peer: certificate, token, attested tenant and service"]) --> usable{"Role deviceControl or telemetry,<br/>peer active and unexpired?"}
    usable -->|no| deny(["Denied"])
    usable -->|yes| select["Host access policy selects bindings"]
    select --> count{"Exactly one binding,<br/>or an explicit aggregate?"}
    count -->|no| deny
    count -->|yes| auth["Authenticate every selected binding"]
    auth --> method{"Binding method"}
    method -->|token| token["Constant-time token check against<br/>the current credential revision"]
    method -->|certificate| cert["Certificate check"]
    method -->|both| both["Certificate check and token check,<br/>both must pass"]
    method -->|prearranged| external["Host external authenticator"]
    token -->|fails| deny
    cert -->|fails| deny
    external -->|"no identity confirmed"| deny
    both -->|"either fails, for example<br/>valid certificate with an invalid token"| deny
    token --> perm{"Permission in the union<br/>of the bindings?"}
    cert --> perm
    both --> perm
    external --> perm
    perm -->|no| deny
    perm -->|yes| current["Under a lock: same revision, same bindings,<br/>still valid, one use"]
    current -->|changed| deny
    current -->|unchanged| admit(["Admitted"])
```

A binding provisioned with both a certificate and a token is authenticated only
when both pass. One valid credential is not enough ([RFC 9944 section
6.3.1](https://www.rfc-editor.org/rfc/rfc9944.html#section-6.3.1)). The decision
is used once. If the bindings or their revisions change between the check and
the use, the connection is denied and must ask again.

### Certificate check and reverse DNS

```mermaid
flowchart TB
    accTitle: Certificate check and reverse DNS
    accDescr: A certificate must chain to the configured roots. A distinguished name is compared directly. A DNS name also needs a matching reverse DNS name whose evidence is fresh, valid for this probe, or stale within the configured limit.
    chain(["Client certificate"]) --> anchor{"Chains to the configured roots<br/>with clientAuth, not revoked?"}
    anchor -->|no| denied(["Denied"])
    anchor -->|yes| form{"Expected subject is a<br/>distinguished name?"}
    form -->|yes| dn{"Distinguished name matches<br/>under RFC 4514 and 4518 rules?"}
    dn -->|no| denied
    dn -->|yes| ok(["Authenticated"])
    form -->|"no, a DNS name"| san{"SAN dNSName matches?"}
    san -->|no| denied
    san -->|yes| ptr["Reverse DNS lookup of the peer address"]
    ptr --> result{"Evidence from a trusted origin<br/>names the same host?"}
    result -->|"no, negative or none"| denied
    result -->|yes| age{"Age of the evidence"}
    age -->|"before expiry"| ok
    age -->|"TTL zero, positive answer"| probe(["Authenticated for this probe only"])
    age -->|"expired, lookup failed temporarily,<br/>within MaximumPtrStaleness"| stale(["Authenticated on stale data"])
    age -->|otherwise| denied
```

A temporary lookup failure may use the names of an earlier answer. Before their
expiry they count as fresh; without `MaximumPtrStaleness`, expired PTR data
never admits a peer. Every outcome is reported to `IScimPtrDiagnostics` when
the host registers it.

## FDO voucher transfer

Writing a Device's `fdoVoucher` hands the voucher to the FDO owner process. The
sequence below shows the built-in owner forwarding that `AddScimFdoOwner`
registers. A host can process vouchers itself with its own
`IScimFdoVoucherProcessor` instead. With the built-in forwarding the transfer is
staged with the write, and the delivery worker delivers it. It follows the same
retry, blocking and recovery rules as other target deliveries. They are
described in [Events and deliveries](events-and-deliveries.md).

```mermaid
sequenceDiagram
    accTitle: FDO voucher transfer
    accDescr: A Device write stages the voucher transfer in its commit. The delivery worker checks it and imports it at the FDO owner. A matching receipt confirms the transfer; any other result is a failure or an unknown outcome. A transfer that cannot run is blocked, or stays unknown after an earlier import with an unknown outcome.
    autonumber
    participant C as SCIM client
    participant U as Store unit
    participant W as ScimDeliveryWorker
    participant O as Host FDO owner

    C->>U: write Device with fdoVoucher
    U->>U: owner route configured? otherwise 503
    U->>U: stage protected transfer record and delivery in the same commit
    U-->>C: 200 or 201
    W->>W: expired, withdrawn, missing, unreadable, unassigned or owner not authorized?
    alt any of these
        W->>U: reason stored, blocked, or unknown after an uncertain import
    else ready
        W->>O: import the voucher
        alt owner confirms with a receipt
            W->>W: receipt names this message ID, sequence and an evidence ID?
            alt receipt matches
                W->>U: confirmed, evidence ID kept, protected envelope cleared
            else receipt missing or different
                W->>U: outcome unknown, recovery
            end
        else owner reports a failure
            W->>U: failure outcome of the owner
        else exception before cancellation
            W->>U: outcome unknown, recovery
        end
    end
```

A transfer that cannot run names its reason in the delivery message, so an
operator knows what to repair. The first rows come from the voucher copy and its
route, the last ones from the limits of the delivery policy:

| Reason | Meaning | What helps |
| --- | --- | --- |
| `transfer-expired`, message `Blocked` | The lifetime of the voucher copy ended, and no import with an unknown outcome came before. | Write the voucher again. |
| `transfer-expired`, message `Unknown` | The lifetime ended after an import with an unknown outcome. The owner may hold the voucher. | Ask the owner first whether it took over the voucher, and resolve the delivery with that evidence. Write the voucher again only if the owner does not hold it. |
| `transfer-unreadable` | The copy cannot be opened, for example because its protection key is lost or revoked. | Restore the key ring and recover the delivery, or write the voucher again. |
| `transfer-missing` | The copy is absent although its lifetime has not ended. | Write the voucher again. |
| `voucher-withdrawn` | The Device no longer holds this voucher. | Nothing; the next pass ends this delivery, and a replaced voucher has its own. |
| `transfer-unassigned` | The transfer was stored without the route it belongs to. | Clarify with the owner whether it holds the voucher, resolve the delivery, and write the voucher again if it does not. |
| `authorization` | The owner may no longer receive the voucher. | Correct the authorization and recover the delivery. |
| `mapping-generation` | The message belongs to an earlier generation of the mapping. | As for `budget`. |
| `permanent` | The owner refused the import. | Correct the cause at the owner and recover the delivery, or write the voucher again. |
| `transient` or `unknown` | The last attempt failed or had an unknown outcome, and no further attempt is allowed. | As for `budget`. |
| `budget` | `Attempts` or `Budget` of the policy was used up before the next attempt. | If an earlier import had an unknown outcome, ask the owner first. Otherwise write the voucher again. |
| `lease-expired` | A worker stopped during an attempt, and a repetition is not safe or not within the budget. The message is `Unknown`. | Ask the owner first, and resolve the delivery with that evidence. |
| `maximum-age` | The message waited longer than `MaximumAge` of the policy, if the host set one. | As for `budget`. |

The limits of the policy are checked before the voucher copy. A message that
they stopped keeps their reason, also when its copy expires later. With the
default `Budget` of two minutes, a transfer whose first import failed therefore
usually shows `transient`, `unknown` or `budget` and not `transfer-expired`.
`Uncertain` in the result of `InspectAsync` says whether an earlier import had an
unknown outcome.

A stopped delivery does not end its transfer. The copy stays until its deadline,
and the row stays until the delivery is resolved. The row records why the copy
was erased:

| Erasure reason | Cause |
| --- | --- |
| `confirmed` | The owner confirmed the import. |
| `reconciled` | An operator proved the effect at the owner with `ReconcileAppliedAsync`. |
| `retired` | A repair superseded or cancelled the delivery. |
| `transfer-expired` | The deadline passed. |
| `voucher-withdrawn` | The voucher was replaced or removed, or the Device was deleted. |
| `transfer-unassigned` | The [migration of the host](../guides/database-adapters.md#assign-stored-voucher-transfers-to-their-route) found no single route for the transfer. |

The lifetime counts once from the write and is 24 hours unless the route sets
`transferLifetime`. When it ends, the copy can no longer be used: no import
starts with it. The protected copy is erased when the owner confirms, when the
voucher is replaced or removed, or when the Device is deleted. An expired copy
is erased by the next passes of the delivery worker for its route.

Each pass handles at most 100 transfers in total. It erases expired copies, ends
transfers whose delivery is closed, and removes rows past their retention. The
three kinds take turns, so none of them waits for the backlog of another. The
next pass continues with the rest, also after a restart. After an outage with
many expired transfers, encrypted copies can therefore stay in the database for
some passes after their lifetime.

Only a worker that runs the active delivery policy of the route cleans up. The
pass checks this in the same transaction. After `ActivatePolicyAsync`, a worker
of an earlier generation or `PolicyRevision` cleans up nothing any more, so its
shorter retention cannot remove evidence. It can still record the confirmation
of an import that it had started. If no worker of the active policy runs, or the
route is no longer registered, the copies stay until one runs with that route.

The lifetime and the retention belong to the route and not to
`ScimDeliveryOptions`. The comparison of policies does not see them. Give the
delivery policy a new `PolicyRevision` when you change `completedRetention`, and
activate it. Otherwise workers with the old and the new value both clean up.

A transfer belongs to the route that staged it, which includes the collection of
the Device. Two collections may share a tenant, source, owner and mapping. The
passes of one never change a transfer of the other, and each applies its own
lifetime and retention.

Replacing or removing a voucher also ends its open delivery, so a new voucher
does not wait behind it. If an earlier attempt has an unknown outcome, the new
voucher waits until that attempt is resolved. The transfer row stays without the
copy. It records the time of the acceptance, the policy revision and the reason
of the erasure. It is removed after `completedRetention`, which is 90 days by
default.

### Who checks the voucher

The provider checks that the voucher is one PEM block of the type
`OWNERSHIP VOUCHER` and that its content is valid Base64. It does not interpret
the voucher. The component that processes the voucher performs the FDO checks:
the FDO owner behind `IScimFdoOwner`, or the host's own
`IScimFdoVoucherProcessor`. That component is responsible for:

- the signature and hash chain of the voucher entries,
- the owner key: the last entry must name a key that this owner holds,
- the supply chain: the manufacturer and the earlier owners must be trusted,
- the proof of the device: the onboarding protocol must show that the device
  holds the key named in the voucher.

A stored Device or a confirmed import proves none of these on its own.

## Device deletion

Deleting a Device signals that the application no longer expects it on the
network. What that means for network access is the host's decision.

```mermaid
flowchart TB
    accTitle: Device deletion
    accDescr: The host policy assesses a deleted Device. The result is recorded as unassessed, withdrawn locally or without further effect, or a network backend must prove the withdrawal.
    delete(["SCIM DELETE of a Device"]) --> policy["Host IScimDeviceDeletePolicy<br/>receives device id, revision, operation id"]
    policy --> decision{"Decision"}
    decision -->|"none or unassessed"| unassessed(["Journal link device-unassessed"])
    decision -->|"withdrawn locally, with evidence"| local(["device-local-withdrawal"])
    decision -->|"no further effect, with evidence"| none(["device-no-further-effect"])
    decision -->|"requires backend"| pending["device-pending-withdrawal<br/>revoke delivery staged"]
    pending --> backend["Delivery worker calls<br/>IScimDeviceNetworkBackend"]
    backend --> proof{"Withdrawal proof matches?"}
    proof -->|yes| confirmed(["Confirmed"])
    proof -->|no| unknown(["Unknown, recovery"])
```

A deletion never disconnects a device on its own, and it never removes rights
the provider did not contribute. A missing policy is not treated as a
successful withdrawal: the journal records the Device as unassessed.

## Tests of the critical transitions

Each row names one test of the normal case and one of the abort case, as class
and method.

| Transition | Normal case | Abort case |
| --- | --- | --- |
| Admission of a connection | `ScimEndpointAccessTests.TryUseAsync_RealMutualTlsWithBoundLeafPtrAndToken_AdmitsOneFencedUse` | `ScimEndpointAccessTests.TryUseAsync_RealMutualTlsWithOneUnmetCondition_DeniesWithoutUse` |
| Reverse DNS | `ScimEndpointAccessTests.TryUseAsync_FreshTemporaryPtrFailure_AdmitsAndObservesFreshUse` | `ScimEndpointAccessTests.TryUseAsync_UnusableReverseDnsEvidence_Denies` |
| Voucher transfer | `ScimFdoDeliverySpecification.DispatchAsync_PendingVoucher_ConfirmsTheTransferWithTheOwnerProof` | `ScimFdoDeliverySpecification.DispatchAsync_DeadlinePassed_BlocksTheMessageAsExpiredWithoutAnImport` |
| Withdrawal after a Device deletion | `ScimDeviceDeletePolicySpecification.DispatchAsync_RepeatedWithdrawalWithANewContribution_ConfirmsWithTheDurableReceipt` | `ScimDeviceDeletePolicySpecification.DispatchAsync_IndependentBackendWithoutAMatchingDurableReceipt_BlocksWithoutRevoking` |
