# Protect stored data and its keys

This guide sets up the data protection key ring and the agreements a deployment
needs before it stores personal data.

## Persist the key ring

The host owns the data protection key ring. With it, the provider seals device
credentials, write-only custom attributes, operational index keys and voucher
transfers at rest. It also seals search cursors, accepted asynchronous requests,
SET delivery state and conditional write evidence. A key ring that does not
outlive the process makes these values unreadable after a restart. One that the
nodes of an installation do not share makes them unreadable on another node.

`AddScimProvider()` calls `AddDataProtection()` and keeps the ASP.NET Core
defaults. Under these defaults, keys are lost with the process when no user
profile, Azure App Service storage or IIS registry location is available.
Configure persistence and protection of the keys explicitly, for example with
`PersistKeysToFileSystem` on a durable volume or an external key store.

The provider does not verify this at startup, because the effective default
location is not exposed to an application. It does reject an
`EphemeralDataProtectionProvider` for every value that stays stored. These are
device credentials, write-only custom attributes, operational index keys,
voucher transfers and device entries of the journal. Search cursors, accepted
requests, SET delivery state and conditional write evidence accept one, because
they are temporary. [Data protection key management
defaults](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/default-settings?view=aspnetcore-10.0)
and [configuring data
protection](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/overview?view=aspnetcore-10.0)

## Keep the operational index keys

`ScimIndexKeyEnvelopes` holds the wrapped keys of the stored tags for device
identity keys and mirrored members. Rows that depend on such a key can outlive
it, for example after a partial restore. The provider then creates no
replacement, because a new key would hide earlier values from the uniqueness
check. Requests that need the key answer HTTP 503 and change nothing.

Restore the row from the backup that belongs to the database, together with the
Data Protection key that wraps it.

## Record the evidence for device entries

The change journal encrypts two columns of an entry of a Device or an
EndpointApp: the changed paths (`ChangedAttributes`) and the released values
(`ReleasedValues`). The other columns stay readable for anyone who can read the
table. They include `TenantId`, `SourceId`, `ResourceId`, `ResourceType`,
`ActorId`, `Operation`, `OperationId`, the revisions and the time. They show
that a Device exists, when it changed and who changed it. Only the host can
protect them.

The encryption holds only while the key ring stays confidential and available.
Each deployment therefore records its own evidence during qualification:

- The key ring is persisted on durable storage that every instance sharing the
  journal reads, for example with `PersistKeysToFileSystem` or an external key
  store. It is encrypted at rest with `ProtectKeysWithCertificate`, a platform
  key store or an equivalent key encryption key.
- Access to the key ring is limited to the operators who run the provider,
  separately from access to the database.
- Read access to the database is limited to the provider and named operators. An
  operator with that access can read the metadata without the key ring.
- The connection to the database is encrypted and verifies the server. The
  database storage and every backup are encrypted by the host.
- Every database backup has a key ring backup that can decrypt it, and a restore
  test decrypts a device entry from that backup. A backup without its keys
  leaves the device entries unreadable; a key ring backup stored beside the
  database backup loses the separation the encryption provides.
- The host's log storage and log transport are encrypted, including collectors
  that receive SCIM activity. The provider writes no device attribute values to
  its logs, but log encryption at rest and in transit is the host's duty.

[RFC 9944 section 8.6](https://www.rfc-editor.org/rfc/rfc9944.html#section-8.6)
and [ASP.NET Core key encryption at
rest](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/implementation/key-encryption-at-rest?view=aspnetcore-10.0)

## Agree on the fields of each connection

Treat core and extension attributes as sensitive. An identifier can identify a
person directly. A combination such as department, location and job title can
identify someone even when each field alone is shared by many people.

For each connection, agree which fields the sender needs to supply and which
fields each destination may receive. Apply these decisions to the host's write
and read grants. The local account mapping selects fields for the application;
accepted values in the source's SCIM resource retain their own lifecycle.

## Restrict access to the stores

The deploying organizations determine the security and privacy agreements for
transfers across application, organizational and jurisdictional boundaries.
Scope access to the database, backups and protection keys to authorized
operators. Those controls belong to the organization operating each store,
including a third-party managed database.

SCIM endpoint field grants apply to requests processed by the provider. The
provider stores passwords only as Argon2id verifiers. It keeps values that
require protected storage encrypted, as well as the changed paths and released
values of device entries in the journal. It also protects temporary sensitive
input. The database at rest and its backups are
protected by the database operation of the organization. [RFC 7643 section
9.3](https://www.rfc-editor.org/rfc/rfc7643.html#section-9.3) and [RFC 7644
section 7.5](https://www.rfc-editor.org/rfc/rfc7644.html#section-7.5)
