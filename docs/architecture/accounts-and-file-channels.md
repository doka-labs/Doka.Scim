# Accounts, imports and file channels

SCIM resources describe what a provisioning source knows. An application usually
has its own accounts, and some sources cannot speak SCIM at all. This page
explains how the provider connects source Users to local accounts. It also shows
how a file channel runs customer CSV and JSON files as SCIM operations. The
decisions behind it are
[D-019](../decisions/D-019-keep-account-status-rights-and-overrides-under-explicit-defaults.md)
(account status and rights) and
[D-054](../decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md)
(channels). These guides show the setup: [Link users of separate tenants to an
application account](../guides/account-links.md) and [Import customer JSON and a
later CSV with extra fields](../guides/customer-imports.md). A third guide is
[Feed users and groups from CSV or JSON files](../guides/file-channel.md).

## From source Users to a local account

A local account can be linked to SCIM Users of separate tenants, at most one
live User per tenant. Each link contributes rights through the group
memberships of its tenant; one source can lead the account status. A
configured takeover hands the account from one User to another in one
operation.

```mermaid
flowchart LR
    accTitle: Source Users and one local account
    accDescr: Users and Groups of two tenants feed account links and rights. The provider combines them in one local account record and projects it to the account of the host.
    subgraph sources["SCIM inventories"]
        u1["User in tenant A<br/>leading source"]
        u2["User in tenant B"]
        g1["Groups of tenant A"]
        g2["Groups of tenant B"]
    end
    subgraph provider["Provider tables"]
        l1["Account link A"]
        l2["Account link B"]
        rights["Account rights<br/>per link, group and right"]
        account["Local account record<br/>desired status, override, rights"]
    end
    host(["Host account<br/>through ScimLocalAccount"])
    u1 --> l1
    u2 --> l2
    g1 -->|"group right rules"| rights
    g2 -->|"group right rules"| rights
    l1 --> rights
    l2 --> rights
    l1 -->|"status"| account
    l2 --> account
    rights --> account
    account -->|"projection"| host
```

The account mapping runs inside every SCIM write, in the same transaction:

```mermaid
sequenceDiagram
    accTitle: Account mapping in a write
    accDescr: The mapping finds the link of the changed User. It ends a deleted link, attaches an unbound one by takeover or through the host binding, updates a bound one, and projects the account when it changed.
    autonumber
    participant U as Store unit
    participant M as Account mapping
    participant B as Host account binding
    participant P as Projection
    participant H as Host account effects

    U->>M: User changed or deleted
    M->>M: find or create the link of this source User
    alt User deleted
        M->>M: mark link deleted, remove its rights
        M->>P: project the account, if the link was bound
    else link not bound
        alt link deleted, or detached while AutomaticallyRelink is off
            M->>M: link stays unbound, no projection
        else may bind
            M->>M: with a configured takeover, search linked Users with the same key (409 for several)
            alt one linked User found
                M->>M: detach the old link, attach its account to this link
                M->>P: project the account
            else no takeover
                M->>B: resolve the local account
                B-->>M: account identity, or none
                alt identity returned
                    M->>M: attach: link bound, rights rebuilt
                    M->>P: project the account
                else none
                    M->>M: link stays unbound, no projection
                end
            end
        end
    else link bound
        M->>M: update active and paused, status of the leading source
        M->>P: project the account when status, pause or released fields changed
    end
    opt the account is projected
        P->>P: rights of bound, unpaused links, status override, desired status
        P->>U: account event row
        P->>H: deferred outbox entry, or apply the account effect
    end
```

Group changes run the same projection for every account whose rights change. The
membership mapping compares the group right rules with the direct and nested
memberships of each bound link. Nested memberships count only where a rule
allows it.

### Account status

```mermaid
flowchart TB
    accTitle: Effective account status
    accDescr: The status comes from an override, the desired status, or the local baseline after an override ended. Without any of them it stays unmanaged. A security lock makes a managed account inactive.
    start(["Projection"]) --> override{"Status override set<br/>and not expired?"}
    override -->|yes| useOverride["administrative = override"]
    override -->|no| desired{"Desired status known?"}
    desired -->|yes| useDesired["administrative = desired"]
    desired -->|no| ended{"Override just expired<br/>or was ended?"}
    ended -->|yes| baseline["administrative = local baseline"]
    ended -->|no| unmanaged(["No status: the provider<br/>leaves it to the application"])
    useOverride --> locked{"Security lock?"}
    useDesired --> locked
    baseline --> locked
    locked -->|yes| inactive(["effective: inactive"])
    locked -->|no| effective(["effective = administrative"])
```

The desired status comes from the leading source. With the default policy:

- a new account starts inactive (`NewAccountActive` is false);
- losing the leading link deactivates the account (`LostLeaderStatus` is false);
- removing `active` from the leading User keeps the last status
  (`RemovedActiveStatus` is null);
- an inactive source User pauses its link, so its rights stop counting
  (`PauseWhenInactive` is true);
- a SCIM DELETE of the last source keeps the local account unless the host
  enables `DeleteOwnedAccountOnLastSource` and its ownership check agrees.

Expired local overrides are ended by the `ScimAccountMaintenanceWorker`, which
projects the account again. It also removes account data whose period in
`ScimAccountPolicy.Retention` has ended; without a period it removes nothing.
After a pass that ended no override and removed no data it waits one minute, so
an override ends some time after its expiry, not exactly at it. After any other
pass it continues at once. The worker runs only while an account
projection is registered. An application without the HTTP host calls
`IScimAccountOverrideMaintenance.ExpireDueAsync` and
`IScimAccountDataMaintenance.PurgeDueAsync` itself.

### States of an account link

The link state follows from its fields; `Paused` is independent of it.

```mermaid
stateDiagram-v2
    accTitle: Account link states
    accDescr: A link starts unbound, becomes bound to an account, can be detached and bound again, and ends deleted with its source User.
    [*] --> Unbound: first write of the source User
    Unbound --> Bound: host binding resolves an account, or administrative link
    Bound --> Detached: administrative detach, or takeover by another User
    Detached --> Bound: administrative link, or automatic relink when enabled
    Unbound --> Deleted: SCIM DELETE
    Bound --> Deleted: SCIM DELETE
    Detached --> Deleted: SCIM DELETE
    Deleted --> [*]
```

A link and its account carry the generation of the account policy. A changed
policy generation stops writes for links of the old generation until an
administrator reconciles or activates them through the administration and
recovery services.

## File channel

A file channel runs every record of a CSV or JSON file as a SCIM operation of
its configured channel. A channel that may create is the main source of a
customer without SCIM. A channel that may only patch is an extra source next to
SCIM. `Complete` mode treats the file as the whole state of the channel;
`Changes` mode only applies the records it contains.

```mermaid
flowchart TB
    accTitle: File channel run
    accDescr: A run resolves the key of every record, plans the removals and the fields to clear of a complete file, stops when a safeguard is exceeded, and otherwise writes Users, Groups and removals.
    file(["File of Users and Groups"]) --> keys["Per record: read the key and resolve it<br/>through a SCIM search with eq"]
    keys --> match{"Matches?"}
    keys -->|"key repeated in the file"| duplicate(["DuplicateKey"])
    match -->|several| ambiguous(["AmbiguousTarget"])
    match -->|"none, extra source"| missing(["MissingTarget"])
    match -->|"one, or none for a main source"| mode{"Complete mode?"}
    mode -->|no| write
    mode -->|yes| removals["Main source: resources whose externalId the file lacks<br/>Extra source: values of this channel the file lacks, on listed and unlisted resources<br/>none for a kind with unread records or unresolved keys"]
    removals --> guard{"Resources above MaximumRemovalShare,<br/>or one field above MaximumFieldRemovalShare<br/>without a release of this plan?"}
    guard -->|yes| blocked(["Report Blocked, nothing written"])
    guard -->|no| write["Main source: POST or PUT with the key as externalId<br/>Extra source: PATCH of the mapped fields,<br/>clears its own values the record lacks"]
    write --> groups["Groups in two passes,<br/>so members created in this run resolve"]
    groups --> remove["Main source: delete Groups, then delete or deactivate Users<br/>Extra source: clears its own values"]
    remove --> report(["Report per record and per removal"])
```

The defaults stop a run that would remove or clear more than 20 percent of a
kind once the kind holds at least 100 resources. For an extra source the same
limits also apply to each field. A run keeps no state of its own. The store
records for each field the channel that wrote it. The complete run of an extra
source reads these origins for its plan, and each write reads them again before
it clears a value. Each operation passes the field rights,
ranks, validation and events of the SCIM pipeline, so a refused write becomes a
report entry.

## Tests of the critical transitions

Each row names one test of the normal case and one of the abort case, as class
and method.

| Transition | Normal case | Abort case |
| --- | --- | --- |
| Account mapping in a write | `ScimSharedTransactionSpecification.CreateAsync_AllowedCreator_CommitsTheResourceAndTheAccount` | `ScimSharedTransactionSpecification.CreateAsync_HostRejectsAfterTheTargetSave_RollsBackBothContexts` |
| Effective status | `ScimAccountVariantRulesSpecification.InspectAsync_AfterTheFirstLink_NamesTheRuleBehindTheStatus` | `ScimAccountVariantRulesSpecification.InspectAsync_LinkedAccount_ReportsTheSecurityLock` |
| Link of a source User | `ScimTwoSourceAccountTests.LinkAsync_BaseUserApprovedByTheHost_ProjectsTheDirectoryNameWithoutACost` | `ScimTwoSourceAccountTests.LinkAsync_CsvUserNotApprovedByTheHost_ThrowsUnauthorizedAccess` |
| End of a link | `ScimAccountProjectionSpecification.DetachAsync_PreferredProfileOwner_FallsBackToTheNextOwner` | `ScimAccountRuleSpecification.DetachAsync_HostRefusesTheWithdrawal_KeepsTheLinkAndItsRights` |
| File run | `ScimFileChannelSpecification.RunAsync_NewSource_CreatesTheUsersWithTheirKeyAsExternalId` | `ScimFileChannelSpecification.RunAsync_StrictCsvFileWithARejectedRecord_WritesNothing` |
| Removal by a complete file | `ScimFileChannelSpecification.RunAsync_StoredUserWithoutKey_RemovesItFromACompleteSource` | `ScimFileChannelSpecification.RunAsync_CsvFileWithARejectedRecord_CreatesTheReadableUsersAndWithholdsRemovals` |
