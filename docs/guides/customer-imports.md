# Import customer JSON and a later CSV with extra fields

> How it works: [Accounts, imports and file
> channels](../architecture/accounts-and-file-channels.md#file-channel) shows in
> a diagram how a file is resolved and applied.

A customer's identity directory cannot speak SCIM. It sends a personnel number,
a login and a display name as a JSON file. Its personnel system supplies the
locale of the same people as a CSV file later. Both are file channels of the
customer's tenant; they write the same SCIM Users
([D-054](../decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md)).

| Input | Channel | Effect |
| --- | --- | --- |
| Directory JSON | Main source: may create, replace and patch | Creates and replaces the Users; the personnel number becomes their `externalId`. |
| Personnel CSV | Extra source: may only patch | Patches the locale of the User whose `externalId` is the personnel number of the record. It creates no User and never sets `externalId`. |

The [file channel reference](file-channel.md) describes keys, modes, safeguards
and the report.

## Declare both channels

```csharp
services.AddScimChannels(catalog, channels =>
{
    channels.ServiceBase = new Uri("https://scim.example/scim/v2/");
    channels
        .Add(new ScimChannel(
            "directory-file",
            ScimChannelKind.File,
            ScimChannelOperations.Read | ScimChannelOperations.Create | ScimChannelOperations.Replace
                | ScimChannelOperations.Patch,
            [],
            [new ScimChannelResourceGrant(
                "User",
                ["externalId", "userName", "displayName", "active"],
                ["externalId", "userName", "displayName", "active"])]))
        .Add(new ScimChannel(
            "personnel-file",
            ScimChannelKind.File,
            ScimChannelOperations.Read | ScimChannelOperations.Patch,
            [],
            [new ScimChannelResourceGrant("User", ["externalId", "locale"], ["locale"])]));
});
```

Each file run names its channel by id, so the channels need no caller match.
[Run the file](file-channel.md#run-the-file) explains what the caller of a run
decides. Both channels work on the one inventory of the tenant. A field that several channels write
needs a rank for each of them
([D-055](../decisions/D-055-resolve-concurrent-writers-by-a-configured-rank-per-field.md)).

## Run the directory file

The directory file is one JSON array of records:

```json
[{"personnelNumber":"4711","account":{"login":"sample-user"},"label":"Directory Name"}]
```

```csharp
var directory = new ScimFileChannel(
    "directory-file",
    new ScimFileResource(
        new ScimImportMap(
            ScimIdentityResourceTypes.User,
            [
                new ScimImportField(["account", "login"], new ScimFilterPath(null, "userName", null)),
                new ScimImportField(["label"], new ScimFilterPath(null, "displayName", null)),
            ]),
        ["personnelNumber"]),
    ScimSourceRemoval.Deactivate);

var rows = ScimSourceRow.ReadJsonArray(await File.ReadAllBytesAsync(path, cancellationToken));
var report = await directory.RunAsync(
    new ScimFileRunHost(directoryJob, scope.ServiceProvider, catalog, admission),
    new ScimSourceSnapshot(rows, []),
    ScimSourceSyncMode.Complete,
    cancellationToken);
```

A complete directory file deactivates the Users it no longer lists. A change
file only creates and replaces the Users it lists.

## Run the personnel file

The headerless personnel file has two columns: the personnel number and the
locale.

```csv
4711,de-DE
```

```csharp
var personnel = new ScimFileChannel(
    "personnel-file",
    new ScimFileResource(
        new ScimImportMap(
            ScimIdentityResourceTypes.User,
            [new ScimImportField(["locale"], new ScimFilterPath(null, "locale", null))]),
        ["number"]),
    ScimSourceRemoval.Deactivate);

var csv = await ScimCsvSource.ReadAsync(format, stream, columns, SelectRecord, cancellationToken);
var report = await personnel.RunAsync(
    new ScimFileRunHost(personnelJob, scope.ServiceProvider, catalog, admission),
    new ScimSourceSnapshot(csv.Rows, []) { UnreadUsers = csv.Unread },
    ScimSourceSyncMode.Changes,
    cancellationToken);
```

If the personnel file arrives before the directory created the User, its record
reports `MissingTarget` and changes nothing. Run the file again after the
directory file.

A complete personnel file clears the locale where this channel wrote the stored
value: on Users the file no longer lists and on listed Users without a locale. A
locale that another channel wrote stays. When the run would clear the locale of
more than 20 percent of at least 100 Users, it writes nothing and reports the
counts ([Clear a field for many
resources](file-channel.md#clear-a-field-for-many-resources)).

The locale is a field of the SCIM User like any other. A SCIM reader with a read
grant sees it, and a change raises the events of the User.

The sample [Doka.Scim.Accounts](../../samples/Doka.Scim.Accounts/README.md)
runs both files with `import-json` and `import-csv`.
