# Customer JSON and a later personnel CSV

The two files run as two file channels of one tenant inventory. The directory
file is the main source: it creates and replaces the Users, and the personnel
number becomes their `externalId`. The personnel file is an extra source: it
patches only the locale of the User whose `externalId` is its personnel
number. The local scheduler is the trusted caller; in a deployed host, bind
each job to its authenticated service identity.

Set `SCIM_DEMO_DATABASE` to an empty MariaDB demonstration database. The
sample targets MariaDB 12.3 unless `SCIM_DEMO_MARIADB_VERSION` names another
line. Initialize the schema once using the existing account migrations.

```sh
dotnet run --project samples/Doka.Scim.Accounts -- import-init
dotnet run --project samples/Doka.Scim.Accounts -- import-json complete directory.json
dotnet run --project samples/Doka.Scim.Accounts -- import-csv changes personnel.csv
```

The directory file is one JSON array of records.

```json
[{"personnelNumber":"4711","account":{"login":"sample-user"},"label":"Directory Name"}]
```

The headerless personnel file has two columns: the personnel number and the
locale.

```csv
4711,de-DE
```

[CustomerImportCommand.cs](CustomerImportCommand.cs) declares both channels,
their maps and keys. `import-json changes` applies only the listed records;
`import-json complete` also deactivates the Users the file no longer lists.
`import-csv complete` clears the locale that the personnel file wrote on the
Users it no longer lists.

Each command prints one outcome per record without echoing the imported
values and exits with 1 when a record failed or the safeguard blocked the run.
When the store is unavailable, the run stops at the first failed operation,
prints that the store did not confirm completion and exits with 1.
If the personnel file arrives before the directory created the User, its
record prints `MissingTarget`; run it again after the directory file.

The [customer import guide](../../../docs/guides/customer-imports.md) explains
the model.
