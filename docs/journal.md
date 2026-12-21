# Resource change history

The provider commits each resource change and its history in the same EF transaction. A history entry contains the source, actor (the channel id when no host access resolver names one), resource, prior and resulting revision, UTC change time, operation identifier and changed attribute paths. Related group and member changes share one operation identifier. Configured account and delivery mappings can record references to their generation and corresponding target work. Target confirmation and delivery retries have their own lifecycle.

## Audit access

Register a host implementation of `ScimJournalPolicy` in dependency injection. The default retains change metadata, captures no field values and grants no audit reads or administration. Override `Allows` for the relevant tenant, source, actor and resource. Separate overrides control changed path names, retained values and mapping references. `CaptureValue` grants capture at a specific registered leaf; a grant on a complex parent cannot expose its children. Protected attributes, including write-only credentials, have no retained before/after value.

The changed paths and retained values of Device and EndpointApp revisions are encrypted at rest with ASP.NET Core Data Protection under the purpose `Doka.Scim.Journal.Device.v1`, bound to the tenant, source, resource, revision and column. An authorized journal read decrypts them; the identifiers the journal is looked up and ordered by stay readable. `AddScimProvider` registers Data Protection; a store without it answers every Device or EndpointApp write with HTTP 503 and stores nothing. Instances sharing the journal share the key ring. [RFC 9944 section 8.6](https://www.rfc-editor.org/rfc/rfc9944.html#section-8.6)

Use `IScimJournal.ReadAsync` with the authorized scope, resource type and exact resource ID. Pages are ordered by revision. Pass the last revision of a page as the exclusive lower bound of the next page. The UTC time interval is inclusive at the start and exclusive at the end. There is no public SCIM history endpoint. Audit callers may inspect retained history of a deleted resource under the same authorization checks.

History and retention-status reads check the host's grant before querying
the database and again before releasing the result. If the second check
denies access, the caller receives a SCIM error with status 403. This also
applies to an empty history page or an inventory without a retention record.

An audit reader with metadata access alone fetches revision metadata in
one database query. The extra revision used to detect a following page
contributes no value or mapping payload. When authorized, the provider
loads value records and mapping links separately for the returned revisions.
Captured values share a JSON column per revision. The reader releases only
the individual paths and values permitted by the current audit policy.

## Deployment evidence for device entries

The encryption of device entries holds only while the key ring stays confidential and available, so each deployment records its own evidence during qualification:

- The key ring is persisted on durable storage that every instance sharing the journal reads, for example with `PersistKeysToFileSystem` or an external key store, and it is encrypted at rest with `ProtectKeysWithCertificate`, a platform key store or an equivalent key encryption key.
- Access to the key ring is limited to the operators who run the provider, separately from access to the database.
- Every database backup has a key ring backup that can decrypt it, and a restore test decrypts a device entry from that backup. A backup without its keys leaves the device entries unreadable; a key ring backup stored beside the database backup loses the separation the encryption provides.
- The host's log storage and log transport are encrypted, including collectors that receive SCIM activity. The provider writes no device attribute values to its logs, but log encryption at rest and in transit is the host's duty.

[RFC 9944 section 8.6](https://www.rfc-editor.org/rfc/rfc9944.html#section-8.6) and [ASP.NET Core key encryption at rest](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/implementation/key-encryption-at-rest?view=aspnetcore-10.0)

## Retention and erasure

Each inventory starts with a 90-day retention period measured from the UTC change time of each entry. An authorized host administrator can call `SetRetentionAsync` with a positive duration. Shortening it can make existing entries immediately eligible. Lengthening it protects still-retained entries through the new deadline. Already removed entries stay removed.

The provider rechecks the host's administrative grant immediately before
committing a retention change or explicit resource-history erasure. If the
grant has been withdrawn, the operation returns a SCIM error with status
403 and rolls back the transaction, including its removal counters.

The standard ASP.NET Core registration starts the retention worker. It checks at startup and once per minute when no eligible entries are found. Each transaction removes at most 128 entries and records aggregate removal evidence for that inventory. While it removes entries it immediately schedules the next bounded pass. If a pass fails, event 7301 is logged and a later pass retries. A newly eligible entry may remain until a successful pass. Workers recheck the current retention setting inside the deletion transaction.

Use `GetRetentionAsync` to distinguish eligible backlog from the UTC time and totals of actual removals. For explicitly authorized privacy erasure use the resource-scoped, bounded `EraseAsync` and repeat until it returns zero. The aggregate removal evidence contains counts and a timestamp. History maintenance preserves resources, identity reservations, application rights and target work. A custom non-ASP.NET host runs `IScimJournalMaintenance.PurgeDueAsync` on its own schedule and monitors the backlog and failures.

Pending target messages retain the released values needed for their own
delivery even when the matching journal entry has expired. Inspect the
target's delivery status to determine whether the application has applied a
change. An expired journal entry cannot establish that status. The
[journal retention cases](../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Journal/ScimJournalRetentionSpecification.cs)
exercise these independent lifetimes on every database adapter using the
ordinary host registration and the target dispatcher.

## Confirmation of a conditional write

An authenticated provisioning access resolver can supply a `ScimLogicalWriteIdentity` for one logical write. Its operation identifier must distinguish independent requests, even if they have identical bodies. Its client incarnation must distinguish renewed or reassigned identities. Its authorization revision must cover effective object, relationship and field rights, mapping policy and the response contract. The host can derive this identity from a trusted integration envelope. A client-supplied retry header alone does not establish it.

For a changing PUT or PATCH with an applicable precondition, the provider seals evidence in the same journal row and transaction as the mutation. It uses ASP.NET Core Data Protection. Hosts using the standalone routes register Data Protection; multiple instances serving the same inventory share its application discriminator and protected key ring. The journal stores an authenticated encrypted commitment. The commitment binds the request bytes, conditions, logical identity, source, resource, journal operation, revision and selected representation. Each Bulk operation is bound to its original position. A worker also checks the identity captured when it accepted an asynchronous request.

On a false If-Match, Bulk version or evaluable If-Unmodified-Since, the provider returns the current authorized success only if the latest committed change verifies. This creates no second resource change, mapping or publication. A replay of an asynchronous request can produce another completion for the new transaction. A changed request encoding can conservatively yield 412. A missing or purged proof yields 412. An existing proof that cannot be authenticated yields 503. Set `StrictWritePreconditions` on the host grant to require 412 even with valid proof. A failed If-None-Match remains a failure. The original PUT validator rules and PATCH 200/204 selection also apply to confirmed responses.

To use date preconditions, the host can supply `RepresentationLastModified` for the selected representation. The clock must cover every change affecting the representation, including changes to disclosed fields and rights. A resource's modification timestamp alone does not establish that guarantee. See [RFC 9110, section 13.1](https://www.rfc-editor.org/rfc/rfc9110.html#section-13.1) and [RFC 7644, section 3.14](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.14).

A deleted SCIM resource continues to return 404 on subsequent operations. Individual POST requests target a collection or an unbound subject, and they use their regular creation and uniqueness checks. See [RFC 7644, section 3.6](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.6) and [RFC 9110, section 13.2.1](https://www.rfc-editor.org/rfc/rfc9110.html#section-13.2.1). Shared key-ring configuration is described in the [ASP.NET Core Data Protection documentation](https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/overview?view=aspnetcore-10.0).

For requests or selected responses containing protected attributes, the host can supply `ProtectedWriteCommitment`. Its callback receives a transient SHA-256 digest and returns a deterministic MAC of at least 32 bytes under a dedicated key held independently of the Data Protection key ring. The journal only stores the outer encrypted evidence. A deployment with the journal and the Data Protection keys alone therefore cannot test candidate secret values against this evidence. Without the host commitment, a private write proceeds under its normal checks and creates no confirmation proof for those values. An unavailable or malformed configured commitment must fail the operation before commit.
