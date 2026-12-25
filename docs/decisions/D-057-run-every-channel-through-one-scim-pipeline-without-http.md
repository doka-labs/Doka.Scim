---
id: D-057
status: implemented
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Where the rules of a SCIM operation run for SCIM, REST and file channels"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-057 -- Run every channel through one SCIM pipeline without HTTP

## Context and Problem Statement

`Doka.AspNetCore.Scim` and `Doka.EntityFrameworkCore.Scim` both build on
`Doka.Scim.Protocol` and do not reference each other. Before this decision many
checks of a SCIM request ran in the HTTP dispatcher. The file imports lived in
the store package and could not call the dispatcher, so they skipped some of
its checks.
File runs often execute in background jobs without an HTTP request. Under
[D-054](D-054-route-every-input-channel-through-scim-as-a-configured-client.md)
every channel must apply the same rules. Where do the rules of a SCIM
operation run?

## Decision Drivers

- Every rule of a SCIM operation exists once.
- No channel can skip a rule.
- Background file runs need no artificial HTTP request.
- Each channel answers in its own format.

## Considered Options

- One HTTP-free pipeline in the protocol package
- Every channel through the HTTP dispatcher

## Decision Outcome

Chosen option: "One HTTP-free pipeline in the protocol package", because
only then do all channels share every rule.

The provisions of this decision are:

- The pipeline in `Doka.Scim.Protocol` runs the channel configuration, field
  rights, required extensions, ranks, versions per channel, validation,
  preconditions and events.
- The pipeline also applies the operation budget and admission, and refuses a
  write inside a unit of work of the host.
- SCIM over HTTP, REST, CSV and JSON are adapters. An adapter turns its input
  into SCIM operations and the results into its own answer format.
- The HTTP part keeps only HTTP concerns: authentication, transport security,
  body limits and media types.
- The store executes the operations the pipeline hands over and applies no
  rule of its own that a channel could bypass.

### Consequences

- Good, because a rule added once applies to every channel.
- Good, because file runs apply the same checks without HTTP.
- Bad, because checks move out of the dispatcher, and their tests move with
  them.
- Bad, because the pipeline becomes a central type with a wide contract.

### Confirmation

Checks performed by the test suites:

- `ScimResourceOperationSpecification` runs GET, POST and PUT through the
  protocol entry without an HTTP context. It covers a 404 and a 412 refusal.
- `ScimIdentityJourneyTests.CheckOrder` pins the order of the checks for SCIM
  over HTTP after the move.
- `ScimFileChannelSpecification` runs file records without HTTP under field
  rights and ranks; `.Removals` reports a refused record as `Denied`.
- `ScimChannelKindTests` refuses a request mapped to a channel of another
  kind.

- One test per rule and channel kind shows the same refusal, each in the
  answer format of its channel, and the unchanged resource:
  - kind of input: `ScimChannelKindTests.ScimRequest_MappedToARestChannel_Returns403AndLogsTheMismatch`,
    `.RestRequest_MappedToAScimChannel_Returns403ProblemAndLogsTheMismatch`
    and `.FileRun_AsARestChannel_Throws403AndLogsTheMismatch`;
  - operations of the channel:
    `ScimPipelineRuleTests.Scim_PutWhereTheChannelMayNotReplace_Returns403AndKeepsTheUser`,
    `.Rest_PutWhereTheChannelMayNotReplace_Returns403AndKeepsTheUser` and
    `.File_RecordWhereTheChannelMayNotReplace_ReportsDeniedAndKeepsTheUser`;
  - identity check of a creation:
    `ScimPipelineRuleTests.Scim_PostWithoutReadOnTheIdOfTheCreation_Returns404AndCreatesNothing`,
    `.Rest_PutOfANewKeyWithoutReadOnTheIdOfTheCreation_Returns404AndCreatesNothing`
    and `.File_RecordOfANewKeyWithoutReadOnTheIdOfTheCreation_ReportsMissingTargetAndCreatesNothing`,
    a file run without an HTTP context;
  - field rights:
    `ScimPipelineRuleTests.Scim_PutOfAFieldTheChannelMayNotWrite_Returns403AndKeepsTheUser`,
    `.Rest_PutOfAFieldTheChannelMayNotWrite_Returns403AndKeepsTheUser` and
    `.File_RecordOfAFieldTheChannelMayNotWrite_ReportsDeniedAndKeepsTheUser`;
  - ranks: `ScimPipelineRuleTests.Scim_PutChangingAFieldOfAHigherRank_Returns403AndKeepsTheUser`,
    `.Rest_PutChangingAFieldOfAHigherRank_Returns409AndKeepsTheUser`, with
    the 409 of D-055, and
    `.File_RecordChangingAFieldOfAHigherRank_ReportsDeniedAndKeepsTheUser`;
  - validation: `ScimPipelineRuleTests.Scim_PutOfAGivenNameThatIsNoText_Returns400AndKeepsTheUser`,
    `.Rest_PutOfAGivenNameThatIsNoText_Returns422AndKeepsTheUser` and
    `.File_RecordOfAGivenNameThatIsNoText_ReportsInvalidRowAndKeepsTheUser`;
  - preconditions, which compare the version of the channel that D-056
    defines:
    `ScimPipelineRuleTests.Scim_PutWithAStaleIfMatch_Returns412AndKeepsTheUser`,
    `.Rest_PutWithAStaleIfMatch_Returns412AndKeepsTheUser` and
    `ScimFileChannelSpecification.RunAsync_MembersChangedAfterTheyWereKept_ReportsConflictAndKeepsTheNewMembers`.
  - required extensions:
    `ScimPipelineRuleTests.Scim_PutWithoutReadOnARequiredExtension_Returns503AndKeepsTheUser`,
    `.Rest_PutWithoutReadOnARequiredExtension_Returns503AndKeepsTheUser` and
    `.File_RecordWithoutReadOnARequiredExtension_Throws503AndKeepsTheUser`;
  - operation budget: `ScimPipelineRuleTests.Scim_PutThatOutlastsTheBudget_Returns503AndKeepsTheUser`,
    `.Rest_PutThatOutlastsTheBudget_Returns503AndKeepsTheUser` and
    `.File_RecordThatOutlastsTheBudget_Throws503AndKeepsTheUser`;
  - admission: `ScimPipelineRuleTests.Scim_PutWhileTheAdmissionCannotConfirmCapacity_Returns503AndKeepsTheUser`,
    `.Rest_PutWhileTheAdmissionCannotConfirmCapacity_Returns503AndKeepsTheUser`
    and `.File_RecordWhileTheAdmissionCannotConfirmCapacity_Throws503AndKeepsTheUser`;
  - a write inside a unit of work of the host:
    `ScimPipelineRuleTests.Scim_PutBesideUnsavedHostChanges_Returns500AndKeepsTheUser`,
    `.Rest_PutBesideUnsavedHostChanges_Returns500AndKeepsTheUser` and
    `.File_RecordBesideUnsavedHostChanges_Throws500AndKeepsTheUser`.
- Each rule was removed in turn, and the tests of all three channel kinds
  failed in three runs each. Events refuse no write and have no refusal to
  compare.
- Three checks of the pipeline belong to one kind of input by nature and
  have no test per kind. The 401 for a caller without authentication is
  HTTP authentication; a file run has no HTTP caller. The subject alias
  `/Me` exists only for SCIM. Duplicate and member agreements apply to a
  named SCIM client, as D-053 decides.

## Pros and Cons of the Options

### One HTTP-free pipeline in the protocol package

- Good, because the rules exist once for all channels.
- Good, because background runs need no HTTP request.
- Bad, because a large part of the dispatcher moves.

### Every channel through the HTTP dispatcher

- Good, because the checks stay where they are.
- Bad, because file runs need an artificial request or must move to the HTTP
  package.
- Bad, because SCIM over HTTP stays the one path the others attach to.

## More Information

The adapters keep their answer formats: SCIM errors for SCIM, problem
details for REST and a run report for files. Before the move, the file
import skipped the identity check of a SCIM create. File runs now call the
pipeline, and the file run resolves its channel through the same kind check
as SCIM and REST.

### Re-evaluation Triggers

- A rule needs HTTP information that no adapter can pass on.
- The pipeline contract changes for one channel kind only.

### Decision History

- 2026-12-20: Decision recorded with status proposed.
- 2026-12-20: Status changed from proposed to accepted.
- 2026-12-20: Acceptance given by Dominic Kalkbrenner after review of the draft.
- 2026-12-21: The pipeline exists in the protocol package, and HTTP is an
  adapter. The confirmation names its tests; the proof of each rule per
  channel kind stays pending.
- 2026-12-21: The note on the file import describes the state before the move.
- 2026-12-21: A file run resolves its channel through the kind check of the
  channels and refuses a channel of another kind with 403. The confirmation
  names one test per rule and channel kind and the removal of each rule.
- 2026-12-21: Status changed from accepted to implemented.
- 2026-12-21: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-21.
- 2026-12-21: The rules of the pipeline list required extensions, the operation
  budget and the admission. They also list the refusal of a write inside a unit
  of work of the host. The record names one test per channel kind and the
  removal of each rule. The checks that belong to one kind of input are named.
- 2026-12-24: The provisions name all rules of the pipeline that the
  confirmation proves. The context uses the past tense.

### Implementation References

- [src/Doka.Scim.Protocol/Provisioning/ScimResourceOperation.cs](../../src/Doka.Scim.Protocol/Provisioning/ScimResourceOperation.cs)
- [src/Doka.Scim.Protocol/Provisioning/ScimBulkOperation.cs](../../src/Doka.Scim.Protocol/Provisioning/ScimBulkOperation.cs)
- [src/Doka.AspNetCore.Scim/Provisioning/ScimProvisioningDispatcher.cs](../../src/Doka.AspNetCore.Scim/Provisioning/ScimProvisioningDispatcher.cs)
- [tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Store/ScimResourceOperationSpecification.cs](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Store/ScimResourceOperationSpecification.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.CheckOrder.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.CheckOrder.cs)
- [src/Doka.Scim.Protocol/Imports/ScimFileChannel.cs](../../src/Doka.Scim.Protocol/Imports/ScimFileChannel.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Channels/ScimPipelineRuleTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Channels/ScimPipelineRuleTests.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Channels/ScimChannelKindTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Channels/ScimChannelKindTests.cs)

### Sources

- No external sources; repository evidence only.
