# Device and EndpointApp services

RFC 9944 provisions Devices and EndpointApps. The credentials they carry are
used elsewhere: control and telemetry services authenticate EndpointApps, an
FDO owner process takes over vouchers, and the network learns when a Device is
gone. This page explains how the provider supports these services. The
decisions behind it are
[D-025](../decisions/D-025-read-ambiguous-rfc-9944-device-attribute-rules.md)
(attribute readings),
[D-026](../decisions/D-026-bind-device-service-access-to-one-authorized-enrollment.md)
(service access) and
[D-045](../decisions/D-045-trigger-host-network-policy-on-device-deletion-and-keep-device-logs-minimal.md)
(deletion). The guides
[Admit EndpointApps at control and telemetry services](../guides/endpoint-services.md)
and [Decide network access when a Device is deleted](../guides/device-deletion.md)
show the setup.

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

A binding provisioned with both a certificate and a token is authenticated
only when both pass; one valid credential is not enough
([RFC 9944 section 6.3.1](https://www.rfc-editor.org/rfc/rfc9944.html#section-6.3.1)).
The decision is used once: if the bindings or their revisions change between
the check and the use, the connection is denied and must ask again.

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

Writing a Device's `fdoVoucher` hands the voucher to the FDO owner process.
The sequence below shows the built-in owner forwarding that
`AddScimFdoOwner` registers. A host can process vouchers itself with its own
`IScimFdoVoucherProcessor` instead. With the built-in forwarding the transfer
is staged with the write and delivered by the delivery worker, so it follows
the same retry, blocking and recovery rules as other target deliveries,
described in [Events and deliveries](events-and-deliveries.md).

```mermaid
sequenceDiagram
    accTitle: FDO voucher transfer
    accDescr: A Device write stages the voucher transfer in its commit. The delivery worker checks it and imports it at the FDO owner. A matching receipt confirms the transfer; any other result is a failure or an unknown outcome.
    autonumber
    participant C as SCIM client
    participant U as Store unit
    participant W as ScimDeliveryWorker
    participant O as Host FDO owner

    C->>U: write Device with fdoVoucher
    U->>U: owner route configured? otherwise 503
    U->>U: stage protected transfer record and delivery in the same commit
    U-->>C: 200 or 201
    W->>W: transfer expired, envelope missing or voucher not authorized?
    alt any of these
        W->>U: permanent failure, blocked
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
