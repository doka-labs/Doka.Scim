---
id: D-044
status: implemented
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Readings of RFC 7644 where its grammar, prose, examples and errata disagree on filters, PATCH, preconditions, Bulk results, externalId, attribute selection and ignored input"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-044 -- Read ambiguous RFC 7644 rules for filters, PATCH, preconditions and Bulk

## Context and Problem Statement

Several rules of RFC 7644 are stated differently in its ABNF, its prose, its
tables and its examples. Some are the subject of errata that are reported or
held but not verified:

- The filter grammar prints `not` with and without a space before the
  parenthesis. It leaves precedence and recursion inside value paths partly
  implicit (errata 7319 and 7322 reported, 4670 and 4690 held).
- PATCH has several cases that prose, a table and a short example describe
  differently (erratum 8097 and 7122 held). They are `remove` without a path and
  `remove` of an optional attribute that has no value. Filters that select
  nothing and `add` through a value filter are the others.
- Section 3.14 describes weak entity tags for writes, while RFC 9110 requires
  strong comparison for `If-Match`; Bulk `version` has no comparison rule.
- Section 3.7.3 still requires `code` and `description` in a Bulk result. Its
  examples and RFC 9967 use a string `status` and a separate SCIM error
  `response`. Verified erratum 7916 corrects part of the example.
- `externalId` is assigned by the client, and RFC 7643 section 3.1 leaves its
  uniqueness to the client.
- Section 3.9 calls `attributes` and `excludedAttributes` mutually exclusive
  but names no answer to a request that sends both.
- A JSON string in a filter can escape half of a surrogate pair. The grammar
  allows it, but no Unicode text contains it.
- RFC 7643 section 3.1 says a client's `meta` SHALL be ignored, while section
  2.1 makes names case-insensitive. A `meta` can repeat a name in two cases.
- `/Schemas/{id}` takes a URN, and RFC 8141 calls URNs equivalent that differ
  in the case of prefix and namespace.

How does the provider read these rules?

## Decision Drivers

- Each reading follows the normative text and the direction of the errata,
  and states where it goes beyond them.
- A request that cannot do what it asks fails with a specific SCIM error
  instead of a silent partial effect.
- One canonical Bulk result form serves synchronous Bulk and asynchronous
  completions.

## Considered Options

- Explicit Doka readings for each rule, documented as interpretations
- Follow the printed ABNF and examples literally
- Follow the behavior of the major provisioning clients

## Decision Outcome

Chosen option: "Explicit Doka readings for each rule, documented as
interpretations", because the literal text contradicts itself in these places.
An explicit reading gives clients one behavior they can rely on.

The provisions of this decision are:

- Filters: both published `not` forms are accepted; `not` binds before `and`,
  which binds before `or`; parentheses recurse inside one value path element;
  syntax, schema and type are judged separately.
- PATCH: `remove` without a path returns HTTP 400 `noTarget`, as RFC 7644
  section 3.5.2.2 says for an unspecified path. An explicit `"path": null`
  counts as unspecified and also returns `noTarget`. Removing a
  valid, schema-resolved optional target that has no value, or a filter that
  selects nothing, succeeds without change. A `replace` whose filter selects
  nothing returns HTTP 400 `noTarget`. Operations apply in order and
  atomically.
- Filtered `add`. Existing parent records that match the filter are selected and
  missing valid children added. No parent is constructed from the filter. Zero
  matching parents return HTTP 400 `noTarget`. A PATCH that a member agreement
  of [D-053](D-053-map-undefined-client-members-through-named-agreements.md)
  writes follows that record instead. Selecting single values of primitive
  arrays works for every client, as
  [D-027](D-027-limit-client-conventions-to-named-profiles-and-agreements.md)
  decides.
- Preconditions: `If-Match` compares strongly and `If-None-Match` weakly;
  a Bulk `version` is compared like `If-Match` against the canonical version
  of the operation's resource.
- Bulk results: every operation reports a string `status`; a failure carries
  a separate SCIM error under `response`. A completion event uses the same
  single operation form.
- `failOnErrors` 0 sets no threshold, like an absent member, so every
  operation runs. RFC 7644 section 3.7 counts the errors accepted before
  termination, and the example in section 3.7.3 stops after one error with
  `failOnErrors` 1. A threshold of 0 would then stop before any error,
  which no request can mean.
- Once the threshold is reached, every remaining operation is reported with
  status 424, no `scimType` and the detail that the threshold was reached.
  It is not run. Section 3.7 fails the remaining operations, while the
  example in section 3.7.3 omits them. The provider reports them, so every
  operation of the request has a result. RFC 4918 defines 424 for an action
  that depended on a failed action.
- Synchronous and asynchronous Bulk apply both rules alike.
- A resource request with both `attributes` and `excludedAttributes` returns
  HTTP 400 `invalidValue`. Section 3.9 makes them mutually exclusive, and any
  choice between them would release or hide data the client did not name.
  Discovery ignores both, as
  [D-021](D-021-answer-unsupported-methods-paths-and-capabilities-with-scim-errors.md)
  decides.
- A filter literal with an unpaired surrogate returns HTTP 400
  `invalidFilter`. RFC 8259 section 8.2 calls the behavior of such text
  unpredictable, and no stored value can contain it.
- A value a client sends for a read-only attribute is ignored as a whole,
  `meta` included. A name repeated in another case inside it is not judged. A
  body that is not valid JSON, or repeats a name exactly, still returns HTTP
  400.
- `/Schemas/{id}` finds a schema under every URN that RFC 8141 section 3.1 calls
  equivalent. The namespace-specific part is compared octet by octet, so
  `core:2.0:user` stays HTTP 404. The answer carries the registered `id`.
- `externalId`: the provider enforces no uniqueness; duplicates stay
  searchable as several results, isolated per tenant and source.

### Consequences

- Good, because clients get one documented behavior for each contested rule.
- Good, because no PATCH silently does less or more than requested.
- Good, because synchronous and asynchronous Bulk results have the same shape.
- Bad, because a client that relies on the `code`/`description` prose of
  section 3.7.3 does not find those members.
- Bad, because the readings are Doka interpretations; a later erratum may
  choose differently and require a change.
- Bad, because a client that sends `failOnErrors` 0 to stop at the first
  error gets every operation run.

### Confirmation

Checks already performed by the test suites:

- `ScimFilterParserTests` binds `not` before `and` before `or`.
- `ScimPatchParserTests` rejects `remove` without a path with `noTarget`;
  `ScimPatchPrimitiveSelectorTests` removes nothing for absent values and
  rejects a replacement whose selection is empty with `noTarget`;
  `ScimIdentityJourneyTests.UnassignedListChild` returns HTTP 400 `noTarget`
  for a filtered replacement without target.
- `ScimPatchApplicatorTests.OperationOrder` adds a child to a record created
  by an earlier operation and rejects a filtered add before that operation
    with `noTarget`.

- `ScimConditionTests` and `ScimRepresentationTests` reject a weak `If-Match`
  under the host requirement and answer HTTP 304 to the weak form of the
  current tag in `If-None-Match`.
- `ScimCompletionShapeTests` returns the status of a completion as a string;
  `ScimBulkPartResultTests` keeps the error response of a failed part.
- `ScimIdentityJourneyTests.DeviceCore` creates a second resource with the
  same `externalId`, and `ScimTwoSourceAccountTests` returns only the caller's
  source for a shared `externalId`.
- The RFC conformance view lists the statements of RFC 7644 with their tests.

- `ScimPatchParserTests` rejects `remove` with `"path": null` with
  `noTarget`. `ScimPrimitivePatchSelectorHttpTests` applies a primitive
  selector without any agreement.

- `ScimAttributeNotationTests` refuses both selections together, and
  `ScimFilterParserTests` refuses an unpaired surrogate.
- `ScimResourceInputValidatorTests` ignores a read-only value whose members
  repeat in another case and refuses an exact repetition.
- `SchemaDiscoveryTests.Schemas` finds a schema under an equivalent URN and
  answers HTTP 404 to another case in the namespace-specific part.
- `ScimBulkJourneyTests.ErrorThreshold` runs every operation with
  `failOnErrors` 0 and answers 424 to the operation after the threshold 1.
- `ScimAsyncJourneyTests.BulkOriginalIndex` runs every part with
  `failOnErrors` 0 and completes the parts after the threshold 1 with 424.
- `ScimBulkTests.Execution` reports 424 without running an unrelated
  operation after the threshold.

## Pros and Cons of the Options

### Explicit Doka readings for each rule, documented as interpretations

- Good, because every reading is visible and can be revisited per erratum.
- Bad, because the provider carries interpretations other providers may not
  share.

### Follow the printed ABNF and examples literally

- Good, because no interpretation would be needed.
- Bad, because the printed text contradicts itself, so a literal reading
  cannot satisfy all of it at once.

### Follow the behavior of the major provisioning clients

Where the RFC is unclear, the provider accepts and produces what Entra and Okta
send and expect.

- Good, because the most common clients interoperate without configuration.
- Bad, because the clients differ from each other and change their behavior
  without a published specification, so the reading would have no stable
  source.
- Bad, because client-specific deviations already belong to the named
  compatibility profiles of
  [D-027](D-027-limit-client-conventions-to-named-profiles-and-agreements.md).
  Applying them to every client would change the meaning of requests from
  clients that follow the RFC.

## More Information

Confirmation of repeated conditional writes and validators after a
transformed PUT are recorded in
[D-037](D-037-confirm-proven-repeats-of-conditional-writes.md).

### Re-evaluation Triggers

- Any of the errata 4670, 4690, 7122, 7319, 7322 or 8097 is verified or
  rejected.
- A revision of RFC 7644 resolves the Bulk result form.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: It records the technical readings of RFC 7644 that the project
  specification settled with the owner's acceptance before implementation.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-20: A remove with an explicit "path": null counts as an unspecified
  path and returns noTarget. Primitive selectors work for every client, as
  D-027 now decides. The code and its test are pending.
- 2026-12-21: The noTarget answer for a null path and the primitive selector
  without agreement are implemented with their tests.
- 2026-12-21: The record states that failOnErrors 0 sets no threshold and
  that skipped operations receive 424. The confirmation names their tests.
- 2026-12-24: The provision on filtered `add` names the PATCH of a member
  agreement in D-053. Behavior is unchanged.
- 2026-12-24: The record names the readings on exclusive selections, unpaired
  surrogates, read-only input and schema URNs. Repeated names inside a
  read-only value and equivalent schema URNs were refused before.

### Implementation References

- [tests/Doka.Scim.Protocol.Tests/Filters/ScimFilterParserTests.cs](../../tests/Doka.Scim.Protocol.Tests/Filters/ScimFilterParserTests.cs)
- [tests/Doka.Scim.Protocol.Tests/Patch/ScimPatchApplicatorTests.OperationOrder.cs](../../tests/Doka.Scim.Protocol.Tests/Patch/ScimPatchApplicatorTests.OperationOrder.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Conditions/ScimConditionTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Conditions/ScimConditionTests.cs)
- [tests/Doka.Scim.Protocol.Tests/Events/ScimCompletionShapeTests.cs](../../tests/Doka.Scim.Protocol.Tests/Events/ScimCompletionShapeTests.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimPrimitivePatchSelectorHttpTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimPrimitivePatchSelectorHttpTests.cs)
- [src/Doka.Scim.Protocol/Bulk/ScimBulkExecutor.Run.cs](../../src/Doka.Scim.Protocol/Bulk/ScimBulkExecutor.Run.cs)
- [src/Doka.Scim.Protocol/Async/ScimAsyncExecutor.Execution.cs](../../src/Doka.Scim.Protocol/Async/ScimAsyncExecutor.Execution.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Bulk/ScimBulkJourneyTests.ErrorThreshold.cs](../../tests/Doka.AspNetCore.Scim.Tests/Bulk/ScimBulkJourneyTests.ErrorThreshold.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Async/ScimAsyncJourneyTests.BulkOriginalIndex.cs](../../tests/Doka.AspNetCore.Scim.Tests/Async/ScimAsyncJourneyTests.BulkOriginalIndex.cs)

### Sources

- [RFC 7644, System for Cross-domain Identity Management: Protocol](https://www.rfc-editor.org/rfc/rfc7644.html) (primary source; retrieved 2026-10-24). Sections 3.4.2.2, 3.5.2, 3.7.3 and 3.14.
- [RFC 7644, section 3.7, Bulk Operations](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.7) (primary source; retrieved 2026-12-21). `failOnErrors` counts accepted errors, remaining operations fail.
- [RFC 4918, section 11.4, 424 Failed Dependency](https://www.rfc-editor.org/rfc/rfc4918.html#section-11.4) (primary source; retrieved 2026-12-21). 424 for an action that depended on a failed action.
- [RFC 7643, section 3.1, Common Attributes](https://www.rfc-editor.org/rfc/rfc7643.html#section-3.1) (primary source; retrieved 2026-10-24). `externalId` is issued by the provisioning client.
- [RFC 7644, section 3.9, Additional Operation Response Parameters](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.9) (primary source; retrieved 2026-12-24). `attributes` and `excludedAttributes` are mutually exclusive.
- [RFC 8259, section 8.2, Unicode Characters](https://www.rfc-editor.org/rfc/rfc8259.html#section-8.2) (primary source; retrieved 2026-12-24). Unpaired surrogates lead to unpredictable behavior.
- [RFC 8141, section 3.1, URN-equivalence Procedure](https://www.rfc-editor.org/rfc/rfc8141.html#section-3.1) (primary source; retrieved 2026-12-24). Case rules of prefix, namespace and escapes.
- [RFC 9110, section 13.1.1, If-Match](https://www.rfc-editor.org/rfc/rfc9110.html#section-13.1.1) (primary source; retrieved 2026-12-15). Strong comparison for `If-Match`.
- [RFC Errata for RFC 7644](https://www.rfc-editor.org/errata/rfc7644) (primary source; retrieved 2026-10-25). Errata 4670, 4690, 7122, 7319, 7322, 7916 and 8097 and their status.
