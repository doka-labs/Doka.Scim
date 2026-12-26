# Feed users and groups from CSV or JSON files

> How it works: [Accounts, imports and file
> channels](../architecture/accounts-and-file-channels.md#file-channel) shows in
> a diagram how a file is resolved, guarded against mass removal and applied.

Some customers cannot provision over SCIM, and some deliver extra fields next to
SCIM. Both send a CSV or JSON file. The file channel runs every record of such a
file as a SCIM operation of a configured channel
([D-054](../decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md)).
Mappings, field rights, validation, the change journal, durable delivery and the
account projection apply as they do for a SCIM client. The application keeps one
mapping for every channel.

| Concept | Behavior |
| --- | --- |
| Channel | A configured channel of kind `File`. Its operations decide what the file may do; its field grants decide which fields it reads and writes. |
| Main source | A channel that may create. It is the source of a customer without SCIM. It creates, replaces and removes Users and Groups. The key of a record becomes the `externalId` of its resource. |
| Extra source | A channel that may only patch. It runs next to SCIM: it patches the fields of its map on the Users its keys select and never sets `externalId`. |
| Key | Each record carries a key. It resolves through the normal SCIM search with `eq` on the key attribute. One match selects that resource. No match creates it when the channel may create and is an error for the record otherwise. Several matches are an error. |
| Complete run | The file is the complete state of the channel. A main source removes what the file no longer lists. An extra source clears the fields it wrote on the Users the file no longer lists. |
| Change run | The file lists only changed records. Nothing is removed or cleared. |

## Configure the channel

Declare the channel with the other channels of the tenant. A main source needs
`Create`; replacing needs `Replace`, deleting needs `Delete`, and deactivating
a User needs `Patch`. An extra source has `Patch` without `Create`. Both need
`Read`, because every key resolves through a search.

```csharp
services.AddScimChannels(catalog, channels => channels
    .Add(new ScimChannel(
        "hr-file",
        ScimChannelKind.File,
        ScimChannelOperations.Read | ScimChannelOperations.Create | ScimChannelOperations.Replace
            | ScimChannelOperations.Patch | ScimChannelOperations.Delete,
        [ScimChannelCallerMatch.ByScheme("scheduler", "job", "hr-file")],
        [new ScimChannelResourceGrant(
            "User",
            ["externalId", "userName", "name.givenName", "active"],
            ["externalId", "userName", "name.givenName", "active"])]))
    .Add(new ScimChannel(
        "finance-file",
        ScimChannelKind.File,
        ScimChannelOperations.Read | ScimChannelOperations.Patch,
        [ScimChannelCallerMatch.ByScheme("scheduler", "job", "finance-file")],
        [new ScimChannelResourceGrant(
            "User",
            ["urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:employeeNumber"],
            ["urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:costCenter"])])));
```

## Define the file

`ScimFileChannel` names the channel and holds the formats of the records, the
removal rule and the safeguard. `ScimFileResource` binds a `ScimImportMap` to
the key field of the record and the SCIM attribute the key resolves through. A
map cannot map `externalId`: a main source sets it from the key, and an extra
source never sets it. A main source keys its records by `externalId`, which is
the default. An extra source may name any writable single-valued text attribute,
also of an extension or a custom schema. A Group format cannot map `members`;
the channel resolves the members from the member keys of the record. It uses the
key of the Users first, and then the key of the Groups.

```csharp
var hr = new ScimFileChannel(
    "hr-file",
    new ScimFileResource(
        new ScimImportMap(
            ScimIdentityResourceTypes.User,
            [
                new ScimImportField(["login"], new ScimFilterPath(null, "userName", null)),
                new ScimImportField(["given"], new ScimFilterPath(null, "name", "givenName")),
                new ScimImportField(["active"], new ScimFilterPath(null, "active", null)),
            ]),
        ["personnelNumber"]),
    ScimSourceRemoval.Deactivate,
    new ScimFileResource(
        new ScimImportMap(
            ScimIdentityResourceTypes.Group,
            [new ScimImportField(["name"], new ScimFilterPath(null, "displayName", null))]),
        ["groupId"],
        memberKeysField: ["memberKeys"]));

var finance = new ScimFileChannel(
    "finance-file",
    new ScimFileResource(
        new ScimImportMap(
            ScimIdentityResourceTypes.User,
            [new ScimImportField(
                ["cost"],
                new ScimFilterPath(ScimIdentitySchemas.EnterpriseUser.Id, "costCenter", null))]),
        ["number"],
        new ScimFilterPath(ScimIdentitySchemas.EnterpriseUser.Id, "employeeNumber", null)),
    ScimSourceRemoval.Deactivate);
```

### Set the member keys of a Group

A main source replaces the resource of a record: a field the record leaves out
is cleared, as with a SCIM PUT. The member keys are the one exception in a
change run, because a change file often lists a Group only to rename it.

| Member keys of the record | Complete run | Change run |
| --- | --- | --- |
| Absent or `null` | The Group has no members. | The Group keeps its current members. |
| `[]` | The Group has no members. | The Group has no members. |
| `["1001", "1002"]` | The Group has exactly these members. | The Group has exactly these members. |

To keep the members of a stored Group, the run reads the Group and replaces it
with `If-Match` on the version it read. When another writer changed the Group in
between, the record reports `Conflict` and the Group keeps that writer's state.
A later run applies the record again. Members the channel may write but not read
are kept as well. A change to them causes no `Conflict`, because the version the
channel reads does not cover them.

An extra source patches only the fields of its map. In a complete run the record
is the state of the channel's own fields. A field the record leaves out or sets
to `null` is removed, but only where this channel wrote the current value. In a
change run a field the record leaves out stays unchanged, as with a SCIM PATCH;
a field set to `null` is removed.

The map of an extra source may name the `value` of a reference without its
`$ref`, such as only the id of a manager. When a run changes or clears that
`value`, the stored `$ref` is removed with it. The channel needs the right to
write the `$ref`; without it the record reports `Denied`.

## Read the file

A JSON file is one array of record objects. `ScimSourceRow.ReadJsonArray`
reads it with duplicate-property detection and strict UTF-8 and numbers the
records from one.

A CSV file is read with Doka.Tabular. `ScimCsvSource.ReadAsync` takes the
format, the typed row map and a selection that builds the field object of a
row. The result holds the readable records with their record numbers. It also
lists each unread record with its number and an error code, such as
`tabular.conversion.invalidFormat`. The codes contain no value of the file.
A CSV file and a JSON file with the same records produce the same result.

Under the partial strategy of Doka.Tabular only the rejected record is unread.
Under the strict strategy one rejected record withholds all others. The list
then names the rejected records, and one entry without a number and with the
code `withheld` stands for the rest. A record whose selection throws is listed
with `selectionFailed`.

A host with a reader of its own fills `UnreadUsers` and `UnreadGroups` with
`ScimUnreadRecord` items. Its codes must not contain a value of the file.

```csharp
var users = await ScimCsvSource.ReadAsync(format, stream, userMap, SelectUser, cancellationToken);
var snapshot = new ScimSourceSnapshot(users.Rows, []) { UnreadUsers = users.Unread };
```

## Run the file

Run the file in the job's service scope with the identity of its channel. The
caller match of the channel maps that identity to the channel and the inventory
of its tenant, as it does for any caller.

```csharp
var host = new ScimFileRunHost(jobPrincipal, scope.ServiceProvider, catalog, admission);
var report = await hr.RunAsync(host, snapshot, ScimSourceSyncMode.Complete, cancellationToken);
```

Each run has an id, which the report and every journal entry of the run carry.
The default is a random id. Set `RunId` of the host, up to 64 characters, to
use the id of the job instead.

The run resolves the key of every record first. In a complete run it then lists
the removals. A main source searches every resource of a kind and removes those
whose `externalId` the file does not list. An extra source asks the store which
Users carry fields it wrote. It clears those fields on the Users the file does
not list. Then it writes the Users, then the Groups, then removes or clears the
Groups and finally the Users. Each operation commits on its own, so a failed
record rolls back only its own write. A member can be a Group of the same file
that does not exist yet. The Group receives that member in a second pass, so
nested and cyclic Groups resolve. When the member Group could not be created,
the second pass reports `MissingMember` for the Group and the committed first
state stays.

A second run with the same file writes nothing. A write with unchanged input
keeps the version, and the report says `Unchanged`.

Every record resolves its key through one search. The run is admitted as a
whole, so these searches draw on no client search budget
([D-030](../decisions/D-030-limit-searches-with-coordinated-token-buckets.md)
protects the search endpoint from clients). The run works also on a host that
offers clients no filter or sort support. The key attribute of a file
channel needs no read grant: the key search may filter on it and returns only
the resource ids.

## Limit removals with safeguards

| Situation | Behavior |
| --- | --- |
| A complete run would remove or clear more than the maximum share of a kind | Nothing is written. The report is `Blocked` and counts the planned removals. The default share is 0.2 and applies from 100 resources of the kind, as the import safeguards of Okta do. For an extra source the kind counts the Users that carry fields of the channel. Pass `null` to disable it. |
| A record of a kind has no readable key, the snapshot lists unread records, or a key search failed | A complete run removes and clears nothing of that kind and reports `UserRemovalsWithheld` or `GroupRemovalsWithheld`. |
| Two records of the file have the same key | Both report `DuplicateKey` and neither is written. Their key counts as listed, so its resource is not removed. |
| Several resources have the key | The record reports `AmbiguousTarget` and none of them is written. An extra source then withholds its clearing, because it cannot tell which of them the file lists. |
| No resource has the key | A main source creates it; an extra source reports `MissingTarget`. |
| A member key matches no User or Group | The Group reports `MissingMember` and is not written. |

Microsoft Entra's inbound provisioning works on changes: a CSV becomes SCIM bulk
payloads, and a leaver is sent as a disabled record
([concepts](https://learn.microsoft.com/entra/identity/app-provisioning/inbound-provisioning-api-concepts),
[FAQ](https://learn.microsoft.com/entra/identity/app-provisioning/inbound-provisioning-api-faqs)).
That matches a change run. Okta imports the complete state of a directory and
stops an import that would unassign more than 20 percent of the users ([import
safeguards](https://help.okta.com/en-us/Content/Topics/users-groups-profiles/usgp-import-safeguard.htm)).
That matches a complete run with the default safeguard.

## Read the report

`ScimSourceSyncReport` lists one result per record of an executed run and one
per removed or cleared resource. It also lists one per unread record. A result
holds the kind, the record position, the SCIM id and the outcome. The position
is null for a removal and for unread records without a number. The report
contains no field values and no keys.

`ErrorCode` names the reason of a failed record: the code of the reader, or the
SCIM error keyword such as `invalidValue` or `uniqueness`. It is null where the
outcome already says everything. `OperationId` names the operation of the last
write of the record.

A blocked run executes nothing: its report has `Blocked` set, the planned
removal counts `PlannedUserRemovals` and `PlannedGroupRemovals`, and results
only for records that failed planning.

| Outcome | Meaning |
| --- | --- |
| `Created`, `Updated`, `Unchanged` | The record created, replaced or patched its resource, or matched it. |
| `Deactivated`, `Deleted` | A complete run of a main source removed a resource the file no longer lists. |
| `Cleared` | A complete run of an extra source cleared its fields on a User the file no longer lists. |
| `Unreadable` | The reader could not read the record. A complete run then withholds the removals of its kind. |
| `InvalidRow`, `MissingKey` | The record is not an object, a field failed its mapping or validation, or the key is missing. |
| `DuplicateKey`, `AmbiguousTarget`, `MissingTarget`, `MissingMember` | See [Limit removals with safeguards](#limit-removals-with-safeguards). |
| `Denied` | The channel may not write the field or the resource, or a channel of a higher rank holds the field ([D-055](../decisions/D-055-resolve-concurrent-writers-by-a-configured-rank-per-field.md)). |
| `Conflict` | The write conflicted with another identity or a concurrent write. A later run retries it. |

A 5xx answer of a search or a write, such as an unavailable store or a
configuration fault, would fail every later record alike. It ends the run:
`RunAsync` throws the `ScimProtocolException`, and the records written before
it stay committed.

## Trace a write to its file record

A journal entry of a file run carries `RunId` and `RunPosition`, the id of the
run and the number of the record. The entry of a removal has no position. The
`OperationId` of the entry equals the one in the report.

To find the record that set a field, read the
[journal](../reference/change-journal.md) of the resource and take the latest
entry whose changed paths name the field. The journal needs a policy that
grants the reader access. It keeps the entries for its retention period.

## Repeat a run

A run that ended early can run again with the same file. A record whose write
was committed, but whose confirmation was lost, finds its resource by the key.
It reports `Unchanged` and creates no second User, account or delivery.

## Remove or change a channel

A channel is configuration. The resources it wrote belong to the tenant, not to
the channel. After a restart without the channel:

- the Users and Groups stay, and other channels read and write them;
- queued deliveries stay in the database and the delivery worker sends them;
- the recorded field origins stay, so a channel that returns under the same id
  clears only its own fields;
- a run or a request that names the removed channel fails.

To remove the resources as well, run a complete file without records before you
remove the channel. Disable the safeguard for that run, because it blocks a
removal of that size. A new id makes a channel another writer. An extra source
under a new id does not clear the fields it wrote under the old one.

## Run files concurrently

A creation claims the key of its record in the store, as the REST channel
does. When two runs create the same new key at once, one creation wins; the
other finds the winner's resource and replaces it with its record.
