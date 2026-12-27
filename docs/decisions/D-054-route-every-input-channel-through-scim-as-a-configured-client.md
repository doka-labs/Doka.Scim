---
id: D-054
status: implemented
date: 2026-12-27
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "How SCIM, REST, CSV and JSON channels of one tenant reach the users and groups of that tenant, and what discovery each channel sees"
supersedes: []
superseded-by: []
amends: ["D-019"]
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-054 -- Route every input channel through SCIM as a configured client

## Context and Problem Statement

A host maps SCIM resources to its application once. Most customers of a host
provision over SCIM. Some customers can only deliver files, and some deliver
extra fields through a second channel next to SCIM. Such a channel can be a
CSV file, a JSON file or a REST call. Several channels of one customer
describe the same people.

A custom import, a custom REST API or a second mapping per customer duplicates
the work of the host. It also diverges from the SCIM mapping. Two
stores for one field give a reader two answers for one person. How do the
channels of one tenant reach the users and groups of that tenant?

## Decision Drivers

- The host keeps one stable mapping from SCIM resources to its application.
- An extra channel needs configuration and a field mapping, and no host code.
- One person has one value per field, whichever channel wrote it.
- A channel sees and changes only what its configuration lists.
- Standard attributes, extension attributes and custom schemas behave alike.

## Considered Options

- Configured SCIM clients on the tenant inventory
- Extra channels write the local application account next to SCIM

## Decision Outcome

Chosen option: "Configured SCIM clients on the tenant inventory", because the
host keeps one mapping and every value lives in one resource.

The provisions of this decision are:

- All channels of a tenant work on the same inventory. A tenant has one SCIM
  user per person. A host without tenants uses a default tenant.
- A channel is SCIM, REST or a file in CSV or JSON. Each channel is a client
  with a configuration of its own.
- The configuration maps a caller to a channel. It names the issuer or the
  authentication scheme, the claim name and the claim value. Code maps a
  caller only when no configuration matches. Two channels that match one
  caller stop the start when the check detects it; otherwise the request
  receives 403 and a log entry.
- The configuration lists the fields a channel may read and the fields it may
  write. A field the configuration does not list does not exist for the
  channel. The attributes `id`, `schemas` and `meta` are the exception: a channel
  always reads them on a resource of a granted type. RFC 7643 section 3.1
  makes `id` and `meta` common attributes of every resource, and section 3
  requires `schemas`. Writing without reading is allowed, for example for a file.
- A schema extension that the resource type marks `required` is always part
  of a representation a channel reads, with its required attributes. RFC 7643
  section 6 says that such a resource MUST include the extension and those
  attributes, so field rights cannot hide them.
- A field is an attribute path, such as `name.givenName`. A multi-valued
  attribute with a `type` sub-attribute is granted per type value, such as
  `emails[type eq "external"]`. Elements of other types do not exist for
  the channel. Two spellings are one type value when a filter with `eq` takes
  them for equal under `caseExact` of the `type` sub-attribute. Grants, ranks,
  origins and the comparison of a write all use this rule.
- The configuration lists the allowed operations: read and search, POST, PUT,
  PATCH, DELETE and Bulk. Another operation receives 403. A PATCH on a user
  that does not exist receives 404.
- Discovery answers per channel. `/Schemas` and `/ResourceTypes` list only
  the resource types, schemas and attributes the channel may read.
  `/ServiceProviderConfig` reports `bulk` and `patch` as unsupported when the
  channel lacks that operation.
- RFC 7644 section 4 asks `/Schemas` to return all supported schemas.
  Section 2 leaves the authorization model of the provider out of scope.
  The provider reads "supported" as supported for the requesting channel,
  the explicit choice that
  [D-058](D-058-never-let-a-record-replace-a-specification-duty.md) lets a
  record settle.
- A field the channel may only read accepts an equal value and refuses a
  different value with 403. Equality follows the characteristics of the
  attribute, such as `caseExact`, as in a filter with `eq`. Two lists are
  equal when they hold equal elements equally often, in any order. RFC 7643
  section 2.4 gives the order of a list no meaning, so this is the provider's
  reading. An accepted equal value changes nothing: the store keeps its
  spelling, its digits and the order of its elements, also when the same
  request changes another field.
- A field the channel cannot see is ignored like an unknown attribute, and PUT
  keeps its value.
- A channel that marks an element of its own type value `primary` clears the
  marker on the others, which RFC 7644 section 3.5.2 asks of the server. In
  any other case a changed marker on a type value the channel may not write is
  a different value.
- A merge patch of the REST channel that sets a field the channel can neither
  read nor write receives 422 `invalid-row` and changes nothing. RFC 5789
  section 2 applies a patch as a whole or not at all. The provider reads a
  dropped field as a patch applied in part. The answer equals the one for an
  unmapped member, so it does not reveal the field. `null` for such a field asks
  only for its absence, which the record of the channel already shows. It
  changes nothing, and the other members of the patch apply.
- A REST PUT keeps every stored attribute outside the customer format. A
  change of member keys keeps the members the format cannot name. A change file
  that names no members keeps all of them. This holds for values the channel may
  write but not read. RFC 7644 section 3.5.1 lets a PUT consider which
  attributes a client can access or understands. The store keeps the values
  inside the write, so the channel never receives them.
- A customer format can name the `value` of a reference without its `$ref`. A
  REST PATCH or a file run that changes this `value` then also removes the
  stored `$ref`. RFC 7644 section 3.5.2.3 leaves an unnamed sub-attribute
  unchanged, so a SCIM client names both. The customer cannot name the `$ref`,
  so the channel does it. A plain SCIM PATCH that names only the `value` still
  receives 400 when the stored `$ref` contradicts it.
- A channel without SCIM ids names its key field and the SCIM attribute it
  maps to. Each record resolves its key through the normal search with
  `eq`. One match selects that user. No match creates a user when the
  channel may POST and is an error otherwise. Several matches are an error.
  Group members resolve through the same key, first among the users and then
  among the groups.
- One file channel serves CSV and JSON. As the main source of a customer it
  creates, replaces and removes, and its key becomes `externalId`. As an
  extra source it only patches its own fields and never sets `externalId`.
  The removal safeguard applies to both roles.
- A request runs only as a channel of its own kind. A SCIM or REST request
  mapped to a channel of another kind receives 403 and a log entry. A file
  run on such a channel fails at its start.
- A file run is admitted as a whole. Its key searches draw on no client
  search budget, and its key attribute needs no read grant.
- A write of a REST or file channel takes effect only while its key, and the
  key of each member it sets, still selects the resource the channel resolved.
  The store checks this inside the transaction. A key that moved or became
  ambiguous is a conflict, and neither resource is written. A member resolved to
  a group also requires that no user has its key by then.
- Channel writes that decide on the same key run in a serial order. A creation
  that finds a resource with its key stores no second one. A PUT and a file run
  replace that resource. `externalId` gets no unique index, because by
  RFC 7643 section 3.1 the server does not enforce its uniqueness.
- A complete run removes a resource only while the resource has the key and the
  store revision for which the run planned the removal. The run's own Group
  writes also advance the revisions of users. A later revision is therefore
  accepted when the journal shows that operations of this run made every step. An
  extra source clears no user whose new key the file lists.
- A complete file of an extra source is the state of the channel's own
  fields. A field is cleared when a listed record lacks it or leaves it empty,
  and when the file no longer lists the resource. The write clears it only
  where this channel is the origin of the stored value at that moment. It never
  clears a whole list to remove its own type value. A changes file leaves a
  lacking field unchanged.
- A complete file states nothing about a field its format does not name, and
  such a field stays on listed and unlisted resources. When a record of a type
  cannot be read or resolved, the run removes no resource of that type and an
  extra source clears none of its fields. A record of a main source still
  replaces its own resource.
- Before its first write a complete run of an extra source counts, for each
  field, the resources that would lose it and those that carry it from this
  channel. The run writes nothing when more than 20 percent of at least 100
  carriers would lose a field. Both limits are configurable. A release allows
  named fields of one plan. It carries the digest of that plan, so a changed
  plan is blocked again. The report shows the counts without values and
  resource ids.
- A file run has an id. Its report and each journal entry it causes carry that
  id, and the entry names the number of the record. The latest entry that names
  a field leads to the record that last changed its value. It does not prove
  the current origin: under
  [D-055](D-055-resolve-concurrent-writers-by-a-configured-rank-per-field.md)
  another channel can take that over without a change.
- The report of a file run lists each record the reader could not read, with its
  number and an error code. It never contains a value of the file.
- The report calls a record changed when the store changed the resource. This
  includes a field that the channel may write but not read, although the version
  of the channel then stays the same.
- A complete run lists the inventory by keyset over the SCIM id. A concurrent
  creation or deletion then skips and repeats no resource.
- A 5xx answer of a search or a write ends a file run with that error,
  because it would fail every later record alike.
- The REST channel serves `/{prefix}/users/{key}` and `/{prefix}/groups/{key}`
  in the customer format of its mapping. PATCH takes a merge patch, and errors
  are problem details.
- A REST problem that says more than its status carries a stable `code`. Its
  `type` is a base URL followed by the code. The base URL defaults to the
  published guide, and a host can replace it. Other problems use `about:blank`,
  as RFC 9457 section 4.2.1 defines it.
- A well-formed record the channel cannot store receives 422. This covers an
  invalid row, a missing key and a missing member. A record that names a member
  twice is an invalid row. A body that is no JSON object receives 400, and a
  wrong media type 415.
- POST requires an idempotency key; PUT, PATCH and DELETE accept one. The
  fingerprint covers the method, the target and the body.
- The stored receipt of a key holds the status, the resource id and the problem
  code. It holds no record and no text of the answer. A retry receives the first
  status with the current record, or without a body after the record was deleted.
- A finished write always settles its key, even when the client disconnected. A
  committed write never releases it.
- The entity tag of a REST record is a hash of the record bytes. RFC 9110 section
  8.8.1 accepts a collision-resistant hash as a strong validator. The channel
  version of [D-056](D-056-version-each-resource-per-channel.md) cannot serve,
  because it stays the same when a changed field mapping changes the record.
- The start fails for an unknown field path, a write grant on a `readOnly`
  attribute, or an ambiguous caller mapping. It also fails for an undefined
  kind, operation or profile.
- A channel that may create resources needs write grants on the required
  attributes of at least one type it writes. The start fails otherwise. The
  provider diagnostics name every other written type it cannot create, because
  operations apply to all types of a channel.
- Account links remain for separate inventories, such as one person in two
  tenants. They do not join several users of one tenant.
- The account policy names the home tenant, which keeps the account
  records, and the linked tenants whose users link to the same accounts. A
  group mapping names the tenant of its group. A tenant links at most one
  live user to an account; a second link of that tenant receives 409.
- Concurrent group writes of two tenants that change the same linked account
  keep one winner. The other write is rolled back and receives 503 "The
  provisioning inventory is busy." It retries with a fresh context. The account
  mapping then recomputes the rights from the current contributions. Letting
  both writes succeed at once would need a lock on the account across tenants,
  which this record does not provide. SQL Server runs such writes one after
  another, so both succeed and no write is lost.
- A configured takeover links a user that was never linked to the account of a
  user with the same key in a listed inventory. It ends the old link in the same
  operation. The key resolves through the normal search with `eq`, the writing
  user excluded; several matches receive 409. It works across tenants and within
  one tenant.
- A takeover is not the loss of the leading link: the new link continues
  it, and the account keeps its desired status. The default for a lost
  leader of D-019 does not apply.
- An identity provider deactivates a user before it deletes it, so the
  previous user still exists when the person is created again. After a hard
  DELETE the previous user has no live link, and the host links the account
  again with `LinkAsync`.

### Consequences

- Good, because a host maps SCIM once and adds a customer channel by
  configuration.
- Good, because every reader of a field receives the one current value.
- Good, because the configuration shows which channel sees and writes what.
- Good, because the discovery of a channel names only what the channel may
  use.
- Bad, because the private supplement model, its tables and its tests are
  removed or rebuilt.
- Bad, because a host that relied on code delegates for field rights moves
  them into configuration.
- Bad, because two channels of one host receive different discovery
  documents from the same endpoint.
- Neutral, because conflicting writers follow
  [D-055](D-055-resolve-concurrent-writers-by-a-configured-rank-per-field.md),
  and versions follow
  [D-056](D-056-version-each-resource-per-channel.md).

### Confirmation

Checks performed by the test suites:

- `ScimChannelOperationSpecification` reads and writes granted fields of a
  SCIM channel. `ScimRestEndpointTests` covers the REST channel with an
  extension field.
- `ScimRestProblemTests` checks the code, the type and the title of each problem,
  and the configured base URL.
- `ScimRestEndpointTests.Receipts` repeats each write method after later changes,
  after a deletion and after a disconnect behind the commit. It also moves the
  clock over the end of the retention.
- `ScimRestOperationSpecification.Receipts` reads the stored receipt on each
  database engine and finds no value of the record. It also bounds the removal of
  expired keys.
- `ScimFileChannelSpecification` covers the file channel with standard,
  extension and custom schema attributes, including a custom key.
- `ScimRequiredExtensionHttpTests` refuses a grant that hides a required
  extension as a configuration error with 503. Field rights therefore cannot
  hide it.
- `ScimChannelOperationSpecification` answers 403 for an unlisted operation
  and for a different value of a read-only field.
- `ScimChannelOperationSpecification.Fields` accepts an equal value and keeps
  an invisible field on PUT.
- `ScimChannelEqualValueSpecification` sends equal values in another spelling
  and order beside an allowed change. A new read shows the stored form.
- `ScimChannelEqualValueSpecification.TypeValues` sends a type value in another
  spelling by PUT and PATCH. It refuses another case when `caseExact` is true.
  `ScimChannelTypeValueTests` checks grants, ranks and the start in both modes.
- `ScimRestEndpointTests.Hidden` refuses a merge patch that sets an invisible
  field, sub-attribute, element type or member list. It compares the answer with
  the one for an unmapped member. It keeps the stored value when the patch
  carries `null` for such a field and applies the other members.
- `ScimRestEndpointTests.WriteOnly` keeps attributes, list elements and nested
  groups that the channel may write but not read.
  `ScimFileChannelSpecification.ChangeMembers` does the same for a change file.
- `ScimRestEndpointTests.ManagerReference` and
  `ScimFileChannelSpecification.ExtraManager` change, clear and resend the id of
  a manager beside a stored `$ref`.
- `ScimFileChannelSpecification.Keys` and `.Extra` resolve keys with one, no
  and several matches. `.Groups` resolves group members by key.
- `ScimFileChannelSpecification.KeyBinding` and
  `ScimRestOperationSpecification.KeyBinding` change a key between the search
  and the write of records, members, groups and removals.
  `ScimFileChannelSpecification.KeyRaces` holds a creation open while other
  writers store, change and resolve its key.
- `ScimFileChannelSpecification.Extra` clears only the fields the extra
  source wrote. Its safeguard cases block a mass clearing.
- `ScimFileChannelSpecification.Keys` runs a file on a channel that reads no
  field. It reports a new value, a repeated one and a cleared one.
- `ScimFileChannelSpecification.Origins` keeps typed, untyped and complex values
  of other channels, on listed and unlisted resources. It lets another channel
  write between the plan and the write.
- `ScimFileChannelSpecification.FieldSafeguard` checks the share, the minimum and
  the release of a plan. It compares the rows of every table before and after a
  blocked run.
- `ScimChannelStartRuleTests` and `ScimChannelStartupTests` fail the start for
  each invalid configuration listed above.
- `ScimChannelKindTests` refuses a SCIM and a REST request mapped to a channel
  of another kind with 403 and a log entry.
- `ScimFileChannelSpecification.Guards` and `.Concurrency` cover the search
  budget, the key without read grant, the 5xx end and concurrent creations.
- `ScimFileChannelSpecification.Runs` compares the run id, the record number and
  the operation id of the report with the journal. It finds no value of a
  refused record in the report. It also deletes a User between two pages.
- `ScimFileChannelSpecification.Recovery` repeats a record after a lost commit
  confirmation, and restarts the host without the channel.
- `ScimAccountProjectionSpecification.Takeover` refuses a second live link
  of one tenant with 409
  (`LinkAsync_SecondUserOfTheSameTenant_Returns409AndKeepsTheFirstLink`) and
  links a User of another tenant next to the first
  (`LinkAsync_UserOfAnotherTenant_LinksTheSameAccountNextToTheFirstLink`).
- `ScimAccountProjectionHostConcurrentWriteSpecification` keeps one live
  link per tenant when two Users of that tenant link at the same time
  (`PostUser_ConcurrentUsersOfOneTenantForOneAccount_KeepsOneLiveLinkOfTheTenant`).
- `ScimAccountProjectionHostConcurrentWriteSpecification` races group
  replacements of the tenants `tenant` and `partner` on one linked account. One
  succeeds (`PutGroup_ConcurrentReplacementsFromTwoSources_LetOneSucceed`). The
  other receives 503
  (`PutGroup_ConcurrentReplacementsFromTwoSources_AnswerTheOtherWithARetryableScimError`).
  Its retry succeeds and records both rights
  (`PutGroup_RetriedLoser_RecordsBothRightsAndGrantsTheReader`). The class is
  part of the MariaDB, MySQL, PostgreSQL and SQL Server suites.
- `ScimAccountProjectionSpecification.Takeover` hands an account to a new
  User across tenants and within one tenant in one operation
  (`CreateUserAsync_KeyOfALinkedUser_TakesTheAccountOverAndEndsTheOldLink`,
  `CreateUserAsync_KeyOfALinkedUser_ProjectsTheAccountOnceAndKeepsItActive`).
- `ScimAccountProjectionSpecification.TakeoverRules` keeps the account
  active when the takeover ends a leading link
  (`CreateUserAsync_KeyOfALeadingUserFromAnotherSource_KeepsTheAccountActive`)
  and leaves the account unlinked after a hard DELETE
  (`CreateUserAsync_KeyOfADeletedLinkedUser_LeavesTheNewUserUnlinked`).
- `ScimAccountStartupTests` fails the start for a tenant in two policies and
  for a group mapping or a takeover inventory outside the policy.
- `ScimFileChannelSpecification.ExtraClearing` shows the main and the extra
  file channel of one tenant changing the same User
  (`RunAsync_ExtraSourceCompleteFile_KeepsTheFieldsTheMainSourceWrote`).
- `ScimChannelFieldTests` lists only the granted type and its schema to a
  restricted channel. The full channel of the same host receives every
  mounted type and schema.
- `ScimChannelFieldTests` hides an unreadable attribute in a schema. It
  reports `bulk` and `patch` as unsupported for a channel without them and
  as supported for a channel with them.

## Pros and Cons of the Options

### Configured SCIM clients on the tenant inventory

- Good, because all channels share the mapping, the rules and the evidence
  of SCIM.
- Good, because a channel cannot bypass a rule that exists only once.
- Bad, because the configuration model grows with keys, ranks and grants.

### Extra channels write the local application account next to SCIM

- Good, because SCIM resources stay untouched by extra channels.
- Bad, because the host writes a second mapping for every customer channel.
- Bad, because SCIM and the application hold different values for one field.

## More Information

The channel configuration replaces the host delegates for field rights as
the source of truth. A delegate may still narrow a grant, never widen it.
This record amends
[D-019](D-019-keep-account-status-rights-and-overrides-under-explicit-defaults.md),
whose account links now serve only separate inventories. The earlier
supplement model and its code are removed.

### Re-evaluation Triggers

- A customer channel needs a key that the normal search cannot resolve.
- A host needs a channel kind other than SCIM, REST, CSV or JSON.
- A caller mapping cannot be expressed by issuer, scheme and claim.

### Decision History

- 2026-12-20: Decision recorded with status proposed.
- 2026-12-20: Status changed from proposed to accepted.
- 2026-12-20: Acceptance given by Dominic Kalkbrenner after review of the draft.
  The acceptance covers JSON files as one format of the file channel, equality
  by the attribute characteristics, and field grants per type value.
- 2026-12-20: This record amends D-019, whose account links remain only for
  separate inventories.
- 2026-12-20: A required schema extension and its required attributes are always
  part of a representation a channel reads, as RFC 7643 section 6 requires.
  Field rights cannot hide them.
- 2026-12-21: The record adds the channel kind of each input. It adds the file
  run rules for search budget, key read, concurrent creation, complete runs
  and 5xx answers.
- 2026-12-21: The confirmation and the implementation references name the code
  and its tests. A grant that hides a required extension fails as a
  configuration error.
- 2026-12-21: The pending confirmation of the account link rule moves here
  from D-019, which keeps only the reference to this amendment.
- 2026-12-21: The confirmation names the tests of the account link rule and of a
  takeover across tenants and within one tenant. It also names the tests of two
  channels changing one User.
- 2026-12-21: The record adds the tenants of an account policy, the takeover
  of an account by a new user, and the leading status during a takeover. It
  amends D-019 here: a takeover is not the loss of the leading link.
- 2026-12-21: Status changed from accepted to implemented.
- 2026-12-21: A record that was removed before publication no longer appears as
  replaced. The customer import guide joins the implementation references.
- 2026-12-21: Implementation confirmed by the checks under Confirmation in the
  test suites run on 2026-12-21.
- 2026-12-21: Discovery answers per channel. The record justifies this
  reading of RFC 7644 section 4 and names its tests.
- 2026-12-21: The scope names the discovery each channel sees.
- 2026-12-21: The owner kept one winner for concurrent group writes of two
  tenants on one linked account. The record states the 503 for the other write
  as a deliberate limit and names its tests.
- 2026-12-22: SQL Server runs concurrent group writes of two tenants one after
  another, so both succeed; the record states this engine behavior.
- 2026-12-24: A REST merge patch that sets an invisible field is refused as a
  whole. The record ignored that field before, which applied the patch in part.
- 2026-12-24: The REST and file channels keep values outside the customer format
  that the channel may write but not read. Such a write removed them before.
- 2026-12-24: The REST and file channels remove a stored `$ref` together with
  the identifier the customer changes. Such a change was refused before.
- 2026-12-24: REST problems carry a code and a configurable type. An invalid row,
  a missing key and a missing member receive 422 instead of 400.
- 2026-12-24: PUT, PATCH and DELETE accept an idempotency key. A receipt without
  personal data replaces the stored answer.
- 2026-12-24: The record states why the entity tag of a REST record is a hash of
  its bytes and not the channel version.
- 2026-12-24: A file run has an id that its journal entries carry. Its report
  names each unread record with a code; it only counted them before.
- 2026-12-24: A complete file run pages by the SCIM id. It paged by an index
  before, which a concurrent write could shift.
- 2026-12-24: The REST channel refuses a record that names a member twice. The
  last value won before.
- 2026-12-24: The start refuses undefined channel values and a creating
  channel that cannot supply the required attributes of any type. Before, only
  the first request showed both.
- 2026-12-25: The record names the attributes that every channel reads.
- 2026-12-26: The provision on a merge patch that sets an invisible field names
  422 `invalid-row` and the effect of `null`. It still named 400, although an
  invalid row has received 422 since 2026-12-24.
- 2026-12-26: Dominic Kalkbrenner decided that a complete run of an extra source
  is blocked as a whole when it would clear one field too often. The record adds
  the counts and the release of a plan.
- 2026-12-26: The record names the stored origin at the time of the write as the
  condition for clearing a field. It no longer derives the origin from the
  latest journal entry.
- 2026-12-26: The store checks the key of a channel write inside its
  transaction, and a removal compares the key it was planned for. A write
  reached the resource of the earlier search before, even after its key moved.
- 2026-12-26: The record defines equal values of lists, keeps the stored form of
  an equal value and names the one `primary` marker a channel may clear.
- 2026-12-26: The file report follows the change in the store. It called a record
  unchanged before when only a field changed that the channel cannot read.
- 2026-12-27: The record defines when two spellings are one type value. Grants,
  ranks and origins ignored only the case before, so a composed and a decomposed
  spelling were two type values.
- 2026-12-27: A removal also requires the planned store revision, and a member
  group requires that no user has its key. The key alone did not show a change by
  another writer. An extra source clears no field outside its format and none
  while the removals of the type are withheld.

### Implementation References

- [src/Doka.Scim.Protocol/Channels/ScimChannel.cs](../../src/Doka.Scim.Protocol/Channels/ScimChannel.cs)
- [src/Doka.Scim.Protocol/Channels/ScimChannelCompiler.cs](../../src/Doka.Scim.Protocol/Channels/ScimChannelCompiler.cs)
- [src/Doka.Scim.Protocol/Channels/ScimChannelRegistry.cs](../../src/Doka.Scim.Protocol/Channels/ScimChannelRegistry.cs)
- [src/Doka.Scim.Protocol/Channels/ScimChannelAccessResolver.cs](../../src/Doka.Scim.Protocol/Channels/ScimChannelAccessResolver.cs)
- [src/Doka.Scim.Protocol/Imports/ScimFileChannel.cs](../../src/Doka.Scim.Protocol/Imports/ScimFileChannel.cs)
- [src/Doka.Scim.Protocol/Provisioning/ScimTypeValueComparer.cs](../../src/Doka.Scim.Protocol/Provisioning/ScimTypeValueComparer.cs)
- [src/Doka.Scim.Protocol/Provisioning/ScimOwnFields.cs](../../src/Doka.Scim.Protocol/Provisioning/ScimOwnFields.cs)
- [src/Doka.Scim.Protocol/Provisioning/ScimKeyBinding.cs](../../src/Doka.Scim.Protocol/Provisioning/ScimKeyBinding.cs)
- [src/Doka.Scim.Protocol/Rest/ScimRestOperation.cs](../../src/Doka.Scim.Protocol/Rest/ScimRestOperation.cs)
- [src/Doka.Scim.Protocol/Rest/ScimRestIdempotency.cs](../../src/Doka.Scim.Protocol/Rest/ScimRestIdempotency.cs)
- [src/Doka.Scim.Protocol/Rest/ScimRestProblem.cs](../../src/Doka.Scim.Protocol/Rest/ScimRestProblem.cs)
- [src/Doka.EntityFrameworkCore.Scim/Rest/EfScimIdempotencyStore.cs](../../src/Doka.EntityFrameworkCore.Scim/Rest/EfScimIdempotencyStore.cs)
- [src/Doka.EntityFrameworkCore.Scim/Provisioning/EfScimFieldOriginLookup.cs](../../src/Doka.EntityFrameworkCore.Scim/Provisioning/EfScimFieldOriginLookup.cs)
- [src/Doka.EntityFrameworkCore.Scim/Accounts/ScimAccountMapping.Takeover.cs](../../src/Doka.EntityFrameworkCore.Scim/Accounts/ScimAccountMapping.Takeover.cs)
- [src/Doka.EntityFrameworkCore.Scim/Accounts/ScimAccountRegistrations.cs](../../src/Doka.EntityFrameworkCore.Scim/Accounts/ScimAccountRegistrations.cs)
- [docs/guides/account-links.md](../guides/account-links.md)
- [tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Channels/ScimChannelOperationSpecification.cs](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Channels/ScimChannelOperationSpecification.cs)
- [tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Imports/ScimFileChannelSpecification.cs](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Imports/ScimFileChannelSpecification.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Channels/ScimChannelKindTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Channels/ScimChannelKindTests.cs)
- [src/Doka.Scim.Protocol/Channels/ScimChannelDiscoveryResolver.cs](../../src/Doka.Scim.Protocol/Channels/ScimChannelDiscoveryResolver.cs)
- [src/Doka.Scim.Protocol/Discovery/ScimDiscoveryAccess.cs](../../src/Doka.Scim.Protocol/Discovery/ScimDiscoveryAccess.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Channels/ScimChannelFieldTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Channels/ScimChannelFieldTests.cs)
- [tests/Doka.Scim.Protocol.Tests/Channels/ScimChannelStartRuleTests.cs](../../tests/Doka.Scim.Protocol.Tests/Channels/ScimChannelStartRuleTests.cs)
- [docs/guides/customer-imports.md](../guides/customer-imports.md)
- [docs/guides/file-channel.md](../guides/file-channel.md)
- [docs/guides/rest-channel.md](../guides/rest-channel.md)

### Sources

- [RFC 7643 section 3](https://www.rfc-editor.org/rfc/rfc7643#section-3) (primary source; retrieved 2026-12-25). `schemas` is a required attribute of every representation.
- [RFC 7643 section 3.1](https://www.rfc-editor.org/rfc/rfc7643#section-3.1) (primary source; retrieved 2026-12-19). `externalId` is issued by the provisioning client and scoped to its domain. The server does not enforce its uniqueness.
- [RFC 7643 section 6](https://www.rfc-editor.org/rfc/rfc7643#section-6) (primary source; retrieved 2026-10-24). A resource MUST include a required schema extension and its required attributes.
- [RFC 7644 section 3.12](https://www.rfc-editor.org/rfc/rfc7644#section-3.12) (primary source; retrieved 2026-12-19). 403 means the operation is not permitted based on the supplied authorization.
- [RFC 7644 section 3.5.1](https://www.rfc-editor.org/rfc/rfc7644#section-3.5.1) (primary source; retrieved 2026-12-19). A PUT may consider which attributes a client has access to.
- [RFC 7644 section 4](https://www.rfc-editor.org/rfc/rfc7644#section-4) (primary source; retrieved 2026-12-21). `/Schemas` returns all supported schemas.
- [RFC 7644 section 2](https://www.rfc-editor.org/rfc/rfc7644#section-2) (primary source; retrieved 2026-12-21). The authorization model is beyond the scope of the specification.
- [Microsoft Entra: how application provisioning works](https://learn.microsoft.com/en-us/entra/identity/app-provisioning/how-provisioning-works) (primary source; retrieved 2026-12-21). Soft deletion and unassignment send `active` false, a hard deletion follows after 30 days.
- [Okta SCIM 2.0 guide](https://developer.okta.com/docs/api/openapi/okta-scim/guides/scim-20) (primary source; retrieved 2026-12-21). Okta deactivates users and sends no DELETE for them.
- [RFC 9068](https://www.rfc-editor.org/rfc/rfc9068.html) (primary source; retrieved 2026-12-19). Access tokens carry `client_id`.
- [Microsoft identity platform access token claims](https://learn.microsoft.com/entra/identity-platform/access-token-claims-reference) (primary source; retrieved 2026-12-19). `appid` in v1.0 and `azp` in v2.0 tokens.
- [RFC 5789 section 2](https://www.rfc-editor.org/rfc/rfc5789#section-2) (primary source; retrieved 2026-12-24). A server applies none of the changes when the entire patch cannot be applied.
- [RFC 7396](https://www.rfc-editor.org/rfc/rfc7396) (primary source; retrieved 2026-12-18). Merge patch semantics.
- [RFC 9110 section 8.8.1](https://www.rfc-editor.org/rfc/rfc9110#section-8.8.1) (primary source; retrieved 2026-12-24). A collision-resistant hash of the representation is sufficient for a strong validator.
- [RFC 9110 section 15.5.21](https://www.rfc-editor.org/rfc/rfc9110#section-15.5.21) (primary source; retrieved 2026-12-24). 422 answers content that is well-formed but cannot be processed.
- [RFC 9457](https://www.rfc-editor.org/rfc/rfc9457) (primary source; retrieved 2026-12-24). Problem details. Section 4.2.1 gives `about:blank` no meaning beyond the status.
- [The Idempotency-Key HTTP Header Field, draft 09](https://datatracker.ietf.org/doc/draft-ietf-httpapi-idempotency-key-header/09/) (primary source; retrieved 2026-12-24). An Internet-Draft, not an RFC.
