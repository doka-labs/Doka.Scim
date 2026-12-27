# Resource change history

This reference describes the entries of the change journal, who may read them
and how long they are kept.

## Entries

The provider commits each resource change and its history in the same EF
transaction. A history entry contains the source, actor, resource, prior and
resulting revision, UTC change time, operation identifier and changed attribute
paths. The actor is the channel id when no host access resolver names one.
Related group and member changes share one operation identifier.

An entry of a file run also contains `RunId`, the id of the run, and
`RunPosition`, the number of the record in the file. `RunPosition` is null for a
resource the file no longer lists. Both are null for any other write. See
[Trace a write to its file record](../guides/file-channel.md#trace-a-write-to-its-file-record).

Configured account and delivery mappings can record references to their
generation and corresponding target work. Target confirmation and delivery
retries have their own lifecycle.

## Read access

A host implementation of `ScimJournalPolicy` in dependency injection decides
about access. The default retains change metadata, captures no field values and
grants no audit reads or administration. `Allows` decides for the relevant
tenant, source, actor and resource. Separate overrides control changed path
names, retained values and mapping references.

`CaptureValue` grants capture at a specific registered leaf; a grant on a
complex parent cannot expose its children. Protected attributes, including
write-only credentials, have no retained before/after value.

History and retention-status reads check the host's grant before querying the
database and again before releasing the result. If the second check denies
access, the caller receives a SCIM error with status 403. This also applies to
an empty history page or an inventory without a retention record.

An audit reader with metadata access alone fetches revision metadata in one
database query. The extra revision used to detect a following page contributes
no value or mapping payload. When authorized, the provider loads value records
and mapping links separately for the returned revisions. Captured values share a
JSON column per revision. The reader releases only the individual paths and
values permitted by the current audit policy.

### Pages of a history

`IScimJournal.ReadAsync` takes the authorized scope, resource type and exact
resource ID. Pages are ordered by revision. The last revision of a page is the
exclusive lower bound of the next page. The UTC time interval is inclusive at
the start and exclusive at the end.

There is no public SCIM history endpoint. Audit callers may inspect retained
history of a deleted resource under the same authorization checks.

## Encryption of device entries

The changed paths and retained values of Device and EndpointApp revisions are
encrypted at rest with ASP.NET Core Data Protection under the purpose
`Doka.Scim.Journal.Device.v1`. The encryption is bound to the tenant, source,
resource, revision and column. An authorized journal read decrypts them.

All other metadata stays readable in the database, including tenant, source,
resource ID and type, actor, operation, revisions and time. The host protects it
with access rights, an encrypted connection and encrypted storage and backups.

`AddScimProvider` registers Data Protection; a store without it answers every
Device or EndpointApp write with HTTP 503 and stores nothing. Instances sharing
the journal share the key ring. [RFC 9944 section
8.6](https://www.rfc-editor.org/rfc/rfc9944.html#section-8.6) The guide [Protect
stored data and its
keys](../guides/protect-stored-data.md#record-the-evidence-for-device-entries)
lists the evidence a deployment records for it.

## Retention

Each inventory starts with a 90-day retention period measured from the UTC
change time of each entry. An authorized host administrator can call
`SetRetentionAsync` with a positive duration. Shortening it can make existing
entries immediately eligible. Lengthening it protects still-retained entries
through the new deadline. Already removed entries stay removed.

The provider rechecks the host's administrative grant immediately before
committing a retention change or explicit resource-history erasure. If the grant
has been withdrawn, the operation returns a SCIM error with status 403 and rolls
back the transaction, including its removal counters.

The standard ASP.NET Core registration starts the retention worker. It checks at
startup and once per minute when no eligible entries are found. Each transaction
removes at most 128 entries and records aggregate removal evidence for that
inventory. While it removes entries it immediately schedules the next bounded
pass.

If a pass fails, event 7301 is logged and a later pass retries. A newly eligible
entry may remain until a successful pass. Workers recheck the current retention
setting inside the deletion transaction.

Pending target messages retain the released values needed for their own delivery
even when the matching journal entry has expired. The target's delivery status
shows whether the application has applied a change. An expired journal entry
cannot establish that status. The [journal retention
cases](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Journal/ScimJournalRetentionSpecification.cs)
exercise these independent lifetimes on every database adapter using the
ordinary host registration and the target dispatcher.

## Erasure and maintenance

`GetRetentionAsync` distinguishes eligible backlog from the UTC time and totals
of actual removals. The resource-scoped, bounded `EraseAsync` performs an
explicitly authorized privacy erasure; the host repeats it until it returns
zero. The aggregate removal evidence contains counts and a timestamp.

History maintenance preserves resources, identity reservations, application
rights and target work. A custom non-ASP.NET host runs
`IScimJournalMaintenance.PurgeDueAsync` on its own schedule and monitors the
backlog and failures.
