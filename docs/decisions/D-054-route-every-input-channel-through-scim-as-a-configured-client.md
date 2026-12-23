---
id: D-054
status: implemented
date: 2026-12-22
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
  channel. Writing without reading is allowed, for example for a file.
- A schema extension that the resource type marks `required` is always part
  of a representation a channel reads, with its required attributes. RFC 7643
  section 6 says that such a resource MUST include the extension and those
  attributes, so field rights cannot hide them.
- A field is an attribute path, such as `name.givenName`. A multi-valued
  attribute with a `type` sub-attribute is granted per type value, such as
  `emails[type eq "external"]`. Elements of other types do not exist for
  the channel.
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
  attribute, such as `caseExact`. A field the channel cannot see is ignored
  like an unknown attribute, and PUT keeps its value.
- A merge patch of the REST channel that sets a field the channel can neither
  read nor write receives 400 and changes nothing. RFC 5789 section 2 applies
  a patch as a whole or not at all. The provider reads a dropped field as a
  patch applied in part. The answer equals the one for an unmapped member,
  so it does not reveal the field.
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
  Group members resolve through the same key.
- One file channel serves CSV and JSON. As the main source of a customer it
  creates, replaces and removes, and its key becomes `externalId`. As an
  extra source it only patches its own fields and never sets `externalId`.
  A complete run of an extra source clears the fields this file wrote for
  users it no longer lists. The removal safeguard applies to both roles.
- A request runs only as a channel of its own kind. A SCIM or REST request
  mapped to a channel of another kind receives 403 and a log entry. A file
  run on such a channel fails at its start.
- A file run is admitted as a whole. Its key searches draw on no client
  search budget, and its key attribute needs no read grant.
- Concurrent creations of one key claim it, as on the REST channel. The run
  that loses replaces the resource of the winner.
- A complete file of an extra source is the state of the channel's own
  fields. A field a record lacks or leaves empty is cleared only where this
  channel wrote its value. A changes file leaves a lacking field unchanged.
- A 5xx answer of a search or a write ends a file run with that error,
  because it would fail every later record alike.
- The REST channel serves `/{prefix}/users/{key}` and `/{prefix}/groups/{key}`
  in the customer format of its mapping. PATCH takes a merge patch, errors
  are problem details, and POST requires an idempotency key.
- The start fails for an unknown field path, a write grant on a `readOnly`
  attribute, or an ambiguous caller mapping.
- Account links remain for separate inventories, such as one person in two
  tenants. They do not join several users of one tenant.
- The account policy names the home tenant, which keeps the account
  records, and the linked tenants whose users link to the same accounts. A
  group mapping names the tenant of its group. A tenant links at most one
  live user to an account; a second link of that tenant receives 409.
- Concurrent group writes of two tenants that change the same linked account
  keep one winner. The other write is rolled back and receives 503 "The
  provisioning inventory is busy."; it retries with a fresh context, and the
  account mapping then recomputes the rights from the current contributions.
  Letting both writes succeed at once would need a lock on the account across
  tenants, which this record does not provide. SQL Server runs such writes one
  after another, so both succeed and no write is lost.
- A configured takeover links a user that was never linked to the account
  of a user with the same key in a listed inventory and ends the old link in
  the same operation. The key resolves through the normal search with `eq`,
  the writing user excluded; several matches receive 409. It works across
  tenants and within one tenant.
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
- `ScimFileChannelSpecification` covers the file channel with standard,
  extension and custom schema attributes, including a custom key.
- `ScimRequiredExtensionHttpTests` refuses a grant that hides a required
  extension as a configuration error with 503. Field rights therefore cannot
  hide it.
- `ScimChannelOperationSpecification` answers 403 for an unlisted operation
  and for a different value of a read-only field.
- `ScimChannelOperationSpecification.Fields` accepts an equal value and keeps
  an invisible field on PUT.
- `ScimRestEndpointTests.Hidden` refuses a merge patch that sets an invisible
  field, sub-attribute, element type or member list and compares the answer
  with the one for an unmapped member.
- `ScimRestEndpointTests.WriteOnly` keeps attributes, list elements and nested
  groups that the channel may write but not read.
  `ScimFileChannelSpecification.ChangeMembers` does the same for a change file.
- `ScimRestEndpointTests.ManagerReference` and
  `ScimFileChannelSpecification.ExtraManager` change, clear and resend the id of
  a manager beside a stored `$ref`.
- `ScimFileChannelSpecification.Keys` and `.Extra` resolve keys with one, no
  and several matches. `.Groups` resolves group members by key.
- `ScimFileChannelSpecification.Extra` clears only the fields the extra
  source wrote. Its safeguard cases block a mass clearing.
- `ScimChannelStartRuleTests` and `ScimChannelStartupTests` fail the start for
  each invalid configuration listed above.
- `ScimChannelKindTests` refuses a SCIM and a REST request mapped to a channel
  of another kind with 403 and a log entry.
- `ScimFileChannelSpecification.Guards` and `.Concurrency` cover the search
  budget, the key without read grant, the 5xx end and concurrent creations.

- `ScimAccountProjectionSpecification.Takeover` refuses a second live link
  of one tenant with 409
  (`LinkAsync_SecondUserOfTheSameTenant_Returns409AndKeepsTheFirstLink`) and
  links a User of another tenant next to the first
  (`LinkAsync_UserOfAnotherTenant_LinksTheSameAccountNextToTheFirstLink`).
- `ScimAccountProjectionHostConcurrentWriteSpecification` keeps one live
  link per tenant when two Users of that tenant link at the same time
  (`PostUser_ConcurrentUsersOfOneTenantForOneAccount_KeepsOneLiveLinkOfTheTenant`).
- `ScimAccountProjectionHostConcurrentWriteSpecification` races group
  replacements of the tenants `tenant` and `partner` on one linked account:
  one succeeds (`PutGroup_ConcurrentReplacementsFromTwoSources_LetOneSucceed`),
  the other receives 503
  (`PutGroup_ConcurrentReplacementsFromTwoSources_AnswerTheOtherWithARetryableScimError`),
  and its retry succeeds and records both rights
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
- 2026-12-20: Acceptance given by Dominic Kalkbrenner after review of the draft,
  with JSON files as one format of the file channel, equality by the
  attribute characteristics, and field grants per type value.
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
- 2026-12-21: The confirmation names the tests of the account link rule, of a
  takeover across tenants and within one tenant, and of two channels changing
  one User.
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
  tenants on one linked account; the record states the 503 for the other write
  as a deliberate limit and names its tests.
- 2026-12-22: SQL Server runs concurrent group writes of two tenants one after
  another, so both succeed; the record states this engine behavior.
- 2026-12-24: A REST merge patch that sets an invisible field is refused as a
  whole. The record ignored that field before, which applied the patch in part.
- 2026-12-24: The REST and file channels keep values outside the customer format
  that the channel may write but not read. Such a write removed them before.
- 2026-12-24: The REST and file channels remove a stored `$ref` together with
  the identifier the customer changes. Such a change was refused before.

### Implementation References

- [src/Doka.Scim.Protocol/Channels/ScimChannel.cs](../../src/Doka.Scim.Protocol/Channels/ScimChannel.cs)
- [src/Doka.Scim.Protocol/Channels/ScimChannelCompiler.cs](../../src/Doka.Scim.Protocol/Channels/ScimChannelCompiler.cs)
- [src/Doka.Scim.Protocol/Channels/ScimChannelRegistry.cs](../../src/Doka.Scim.Protocol/Channels/ScimChannelRegistry.cs)
- [src/Doka.Scim.Protocol/Channels/ScimChannelAccessResolver.cs](../../src/Doka.Scim.Protocol/Channels/ScimChannelAccessResolver.cs)
- [src/Doka.Scim.Protocol/Imports/ScimFileChannel.cs](../../src/Doka.Scim.Protocol/Imports/ScimFileChannel.cs)
- [src/Doka.Scim.Protocol/Rest/ScimRestOperation.cs](../../src/Doka.Scim.Protocol/Rest/ScimRestOperation.cs)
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

- [RFC 7643 section 3.1](https://www.rfc-editor.org/rfc/rfc7643#section-3.1) (primary source; retrieved 2026-12-19). `externalId` is issued by the provisioning client and scoped to its domain.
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
- [RFC 9457](https://www.rfc-editor.org/rfc/rfc9457) (primary source; retrieved 2026-12-18). Problem details.
- [The Idempotency-Key HTTP Header Field, draft 09](https://datatracker.ietf.org/doc/draft-ietf-httpapi-idempotency-key-header/09/) (primary source; retrieved 2026-12-18). An Internet-Draft, not an RFC.
