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
| Extra source | A channel that may only patch. It runs next to SCIM: it patches the fields of its map on the Users and Groups its keys select and never sets `externalId`. |
| Key | Each record carries a key. It resolves through the normal SCIM search with `eq` on the key attribute. One match selects that resource. No match creates it when the channel may create and is an error for the record otherwise. Several matches are an error. |
| Complete run | The file is the complete state of the channel. A main source removes what the file no longer lists. An extra source clears the values it wrote that the file no longer names, on listed and on unlisted Users and Groups. |
| Change run | The file lists only changed records. Nothing is removed or cleared. |

## Configure the channel

Declare the channel with the other channels of the tenant. A main source needs
`Create`; replacing needs `Replace`, deleting needs `Delete`, and deactivating
a User needs `Patch`. An extra source has `Patch` without `Create`. Both need
`Read`, because every key resolves through a search.

Set `ServiceBase`, the public base address of the SCIM service. A host that
registers its own `IScimProvisioningAccessResolver` supplies the address there
and can leave it out. Without either, every operation of the run fails with 503.

This example feeds Users only:

```csharp
services.AddScimChannels(catalog, channels =>
{
    channels.ServiceBase = new Uri("https://scim.example/scim/v2/");
    channels
        .Add(new ScimChannel(
            "hr-file",
            ScimChannelKind.File,
            ScimChannelOperations.Read | ScimChannelOperations.Create | ScimChannelOperations.Replace
                | ScimChannelOperations.Patch,
            [],
            [new ScimChannelResourceGrant(
                "User",
                [
                    "externalId", "userName", "name.givenName", "active",
                    "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:employeeNumber",
                ],
                [
                    "externalId", "userName", "name.givenName", "active",
                    "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:employeeNumber",
                ])]))
        .Add(new ScimChannel(
            "finance-file",
            ScimChannelKind.File,
            ScimChannelOperations.Read | ScimChannelOperations.Patch,
            [],
            [new ScimChannelResourceGrant(
                "User",
                [],
                ["urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:costCenter"])]));
});
```

The two channels write different fields, so neither needs a rank. The empty list
holds the caller matches. A file run does not use them, because
`ScimFileChannel` names its channel.

## Define the file

`ScimFileChannel` names the channel and holds the formats of the records, the
removal rule and the safeguards. `ScimFileResource` binds a `ScimImportMap` to
the key field of the record and the SCIM attribute the key resolves through. A
map cannot map `externalId`: a main source sets it from the key, and an extra
source never sets it. A main source keys its records by `externalId`, which is
the default. An extra source may name any writable single-valued text attribute,
also of an extension or a custom schema.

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
                new ScimImportField(
                    ["personnelNumber"],
                    new ScimFilterPath(ScimIdentitySchemas.EnterpriseUser.Id, "employeeNumber", null)),
            ]),
        ["personnelNumber"]),
    ScimSourceRemoval.Deactivate);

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

The personnel number of the first file becomes the `externalId` and the
`employeeNumber` of a User. The second file finds its Users by that
`employeeNumber`.

A main source describes the whole inventory of the kinds it has a format for.
Its complete run also removes resources that another channel created. A channel
without a Group format touches no Group.

## Add Groups to a file

A file that feeds Groups needs three things: a grant for the type `Group`, a
Group format and the records of the Groups. A complete file must list every
Group that shall stay, with its members. A complete run of a main source
deletes every other Group, so the channel then needs `Delete`.

A Group format cannot map `members`. The channel resolves the members from the
member keys of the record. It uses the key of the Users first, and then the key
of the Groups. When a User receives the key of a member Group before the write,
the record reports `Conflict`, and neither of the two becomes a member.

```csharp
channels.Add(new ScimChannel(
    "directory-file",
    ScimChannelKind.File,
    ScimChannelOperations.Read | ScimChannelOperations.Create | ScimChannelOperations.Replace
        | ScimChannelOperations.Patch | ScimChannelOperations.Delete,
    [],
    [
        new ScimChannelResourceGrant(
            "User",
            ["externalId", "userName", "active"],
            ["externalId", "userName", "active"]),
        new ScimChannelResourceGrant(
            "Group",
            ["externalId", "displayName", "members"],
            ["externalId", "displayName", "members"]),
    ]));
```

```csharp
var directory = new ScimFileChannel(
    "directory-file",
    new ScimFileResource(
        new ScimImportMap(
            ScimIdentityResourceTypes.User,
            [new ScimImportField(["login"], new ScimFilterPath(null, "userName", null))]),
        ["number"]),
    ScimSourceRemoval.Deactivate,
    new ScimFileResource(
        new ScimImportMap(
            ScimIdentityResourceTypes.Group,
            [new ScimImportField(["name"], new ScimFilterPath(null, "displayName", null))]),
        ["groupId"],
        memberKeysField: ["memberKeys"]));

var users = ScimSourceRow.ReadJsonArray("""
    [{"number":"1001","login":"anna"},{"number":"1002","login":"ben"}]
    """u8.ToArray());

var groups = ScimSourceRow.ReadJsonArray("""
    [{"groupId":"staff","name":"Staff","memberKeys":["1001","1002"]},
    {"groupId":"all","name":"Everyone","memberKeys":["staff"]}]
    """u8.ToArray());

var snapshot = new ScimSourceSnapshot(users, groups);
```

When a reader could not read a Group record, name it in `UnreadGroups`. The run
then removes no Group.

### Set the member keys of a Group

A main source replaces the resource of a record: a field the record leaves out
is cleared, as with a SCIM PUT. The member keys are the one exception in a
change run, because a change file often lists a Group only to rename it.

| Member keys of the record | Complete run | Change run |
| --- | --- | --- |
| Absent or `null` | The Group has no members. | The Group keeps its current members. |
| `[]` | The Group has no members. | The Group has no members. |
| `["1001", "1002"]` | The Group has exactly these members. | The Group has exactly these members. |

A complete run that [withholds the removals](#limit-removals-with-safeguards) of
Groups treats absent member keys as a change run does.

The table needs a `memberKeysField`. A Group format without one never changes
members, in either mode.

To keep the members of a stored Group, the run reads the Group and replaces it
with `If-Match` on the version it read. When another writer changed the Group in
between, the record reports `Conflict` and the Group keeps that writer's state.
A later run applies the record again. Members the channel may write but not read
are kept as well. A change to them causes no `Conflict`, because the version the
channel reads does not cover them.

### Patch the fields of an extra source

An extra source patches only the fields of its map.

| Value of the record | Complete run | Change run |
| --- | --- | --- |
| Absent | The values this channel wrote are cleared. | Unchanged. |
| `null` or `[]` | The values this channel wrote are cleared. | The field is removed, as with a SCIM PATCH. |
| A list with types, such as only a `work` email | The listed types are set. Other types are cleared where this channel wrote them. | The list of the record replaces the stored list. |
| Part of a complex value, such as only `givenName` | The named parts are set. Other parts are cleared where this channel wrote them. | The named parts are set. |

A complete run clears only fields that the format names, on listed and on
unlisted resources. A field you take out of the map keeps its value, and so do
the members of a Group when the format has no `memberKeysField`.

The store decides at the time of the write which channel wrote the stored value.
A value that another channel wrote or sent again since then stays, also when it
is the same value. The result counts such fields in `KeptFields`. The same rule
holds for the members of a Group: members of one type, such as `User`, count as
one field.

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

Run the file in the service scope of the job. The channel id of
`ScimFileChannel` selects the channel, whoever the caller is. A caller match or
an `IScimChannelResolver` plays no part. The host therefore decides itself which
job may run which file.

The principal is the caller of every operation. A registered
`IScimProvisioningAccessResolver` receives it and can refuse the operation or
narrow its rights.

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
Users and Groups carry values it wrote. It plans to clear those the file no
longer names. The run checks the [safeguards](#limit-removals-with-safeguards)
on this plan. Then it writes the Users, then the Groups, then removes or clears
the Groups and finally the Users. Each operation commits on its own, so a failed
record rolls back only its own write. A member can be a Group of the same file
that does not exist yet. The Group receives that member in a second pass, so
nested and cyclic Groups resolve. When the member Group could not be created,
the second pass reports `MissingMember` for the Group. The first write stays
stored, and `CommittedOutcome` of the result names what it did. The same holds
when the second write fails.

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
| A complete run would remove or clear more than the maximum share of a kind | Nothing is written. The report is `Blocked` and counts the planned removals. The default share is 0.2 and applies from 100 resources of the kind, as the import safeguards of Okta do. For an extra source the kind counts the resources that carry values of the channel. Pass `null` to disable it. |
| A complete run of an extra source would clear more than the maximum share of one field | Nothing is written, neither a record nor a removal. The report is `Blocked`. See [Clear a field for many resources](#clear-a-field-for-many-resources). |
| A CSV file lacks an agreed column | The reader reports each record with `tabular.schema.missingColumn`. The records count as unread, so nothing is cleared. |
| A record of a kind has no readable key, the snapshot lists unread records, or a key search failed | A complete run keeps unlisted resources of that kind and reports `UserRemovalsWithheld` or `GroupRemovalsWithheld`. [Withheld removals](#withheld-removals) describes what still applies. |
| Two records of the file have the same key, or two spellings of it that select one resource | Both report `DuplicateKey` and neither is written. Their key counts as listed, so its resource is not removed. |
| Several resources have the key, at the start or at the write of the record | The record reports `AmbiguousTarget` and none of them is written. An extra source then withholds its clearing, because it cannot tell which of them the file lists. |
| No resource has the key | A main source creates it; an extra source reports `MissingTarget`. |
| A member key matches no User or Group | The Group reports `MissingMember`, and its members do not change. A member Group that the same file should have created is noticed only in the second pass. The first pass has then stored the Group with its other fields and members, and `CommittedOutcome` says so. |

### Withheld removals

One unreadable record can mean that the file lost more than this record. A
complete run that withholds removals for a kind leaves unlisted resources of
that kind alone. An extra source also keeps its field values on readable records
when the file omits or clears them. A main source still replaces each resource
whose record it can read. The table shows what happens to those records.

| Content of a readable record | Extra source | Main source |
| --- | --- | --- |
| A new value | It is written. | It is written. |
| An absent field | The value stays. | The value is cleared, because the record replaces its resource. |
| `null` or `[]` | The value stays. | The value is cleared. |
| Absent or `null` member keys | The members stay. | The members stay. |
| `[]` as member keys | The members stay. | The Group has no members. |

The other kind is not affected: an unreadable User withholds nothing of the
Groups. To clear a field on purpose, repair the file or send a change run.

### Clear a field for many resources

A JSON file can lose a property in every record, and the file still looks
complete. A complete run of an extra source therefore counts per field before
its first write:

- `Planned` is the number of resources whose value of the field would be
  cleared, on listed and on unlisted resources. Each resource counts once.
- `Carriers` is the number of resources whose value of the field this channel
  wrote before the run.
- All types of a list count as one field, such as `emails`.

The run is blocked when a field has at least 100 carriers and more than 20
percent of them would lose it. At 100 carriers, 20 pass and 21 block. Set
`maximumFieldRemovalShare` and `fieldSafeguardMinimum` to change the limits. The
share cannot be disabled.

A field with fewer carriers than the minimum is not protected: a faulty file can
clear it completely. Lower `fieldSafeguardMinimum` for a small customer, or send
a change run, which clears nothing that a record leaves out.

The report lists the counts in `FieldRemovals` and names the plan in
`PlanDigest`. Both contain no value and no resource id. When the removal is
intended, run the same file with a release:

```csharp
var host = new ScimFileRunHost(job, scope.ServiceProvider, catalog, admission)
{
    FieldRemovalRelease = new ScimFieldRemovalRelease(
        blocked.PlanDigest,
        blocked.FieldRemovals.Where(removal => removal.Field == "locale")),
};
```

The release applies only to the plan somebody reviewed. The digest covers the
tenant, the inventory, the channel, the resources and the fields to clear. When
one of them differs in the next run, the release has no effect and that run is
blocked again. An exceeded field that the release does not name keeps the run
blocked. A release does not lift the limit for removed resources.

A run that passed the check is not atomic. Each record still commits on its own,
and a failed record leaves the others stored.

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

A blocked run executes nothing. Its report has `Blocked` set and holds the
planned counts `PlannedUserRemovals`, `PlannedGroupRemovals` and
`FieldRemovals`. It has results only for records that failed planning. They name
the record position and no SCIM id.

| Outcome | Meaning |
| --- | --- |
| `Created`, `Updated`, `Unchanged` | The record created, replaced or patched its resource, or matched it. A Group written in two passes reports the stronger outcome of both. |
| `Deactivated`, `Deleted` | A complete run of a main source removed a resource the file no longer lists. |
| `Cleared` | A complete run of an extra source cleared values on a resource the file no longer lists. It reports `Unchanged` when other channels took over all of them. |
| `Unreadable` | The reader could not read the record. A complete run then withholds the removals of its kind. |
| `InvalidRow`, `MissingKey` | The record is not an object, a field failed its mapping or validation, or the key is missing. |
| `DuplicateKey`, `AmbiguousTarget`, `MissingTarget`, `MissingMember` | See [Limit removals with safeguards](#limit-removals-with-safeguards). |
| `Denied` | The channel may not write the field or the resource, or a channel of a higher rank holds the field ([D-055](../decisions/D-055-resolve-concurrent-writers-by-a-configured-rank-per-field.md)). |
| `Conflict` | The write conflicted with another identity or a concurrent write, a key selects another resource than at the start of the run, or a resource changed since its removal was planned. A later run retries it. |

A 5xx answer of a search or a write, such as an unavailable store or a
configuration fault, would fail every later record alike. It ends the run:
`RunAsync` throws the `ScimProtocolException`, and the records written before
it stay committed.

## Trace a write to its file record

A journal entry of a file run carries `RunId` and `RunPosition`, the id of the
run and the number of the record. The entry of a removal has no position. The
`OperationId` of the entry equals the one in the report.

To find the record that last changed a value, read the
[journal](../reference/change-journal.md) of the resource and take the latest
entry whose changed paths name the field. The journal needs a policy that
grants the reader access. It keeps the entries for its retention period.

That entry does not prove which channel holds the field now. A channel of the
same rank that sends the stored value again takes over the field without a
change and without a journal entry.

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

To retire a channel, remove its registration. This changes no resource.

Do not run a complete file without records to retire a channel. A main source
describes the whole inventory of its resource types. Such a run therefore
removes every User and Group the channel can see, including those that SCIM, a
REST channel or another file created and those without a key. The removal rule
decides whether a User is deleted or deactivated. Use such a run only when you
intend to clear the inventory of the configured types completely, and only then
disable the safeguard for it. When other channels use the same inventory, first
check which resources belong to the retired channel, and remove those one by one.

An extra source never removes a resource. A complete file without records clears
the values that the source still holds. Run it before you remove the
registration if those values must not stay. Both safeguards stop this run on a
larger inventory: pass `null` as `maximumRemovalShare` for it, and release the
fields it reports. A new id makes a channel another writer, so an extra
source under a new id does not clear the fields it wrote under the old one.

## Run files concurrently

Other writers can change a resource between the key search of a run and its
write. Each write therefore resolves its keys again inside its transaction, as
[on the REST channel](rest-channel.md#resolve-record-keys):

- When two runs create the same new key at once, one creation wins. The other
  finds the winner's resource and replaces it with its record. The same happens
  when a SCIM client stored the key first.
- A record whose key selects another resource by then, or none, reports
  `Conflict`. When its key selects several resources, it reports
  `AmbiguousTarget`. The keys of the members of a Group count as well. Nothing
  is written for that record.
- A removal of a main source takes effect only on the state it was planned on.
  When another writer changed the resource since then, or its key changed, the
  resource stays and the removal reports `Conflict`. This holds for each change,
  also when the resource has its old values again. Changes of the run itself,
  such as a Group that lost a member, do not count. The run recognizes them by
  the [change journal](../reference/change-journal.md): when the retention
  removes such an entry during the run, the removal reports `Conflict` as well.
- An extra source clears nothing on a User whose new key the file lists.

Run the file again to plan such a record anew.
