---
id: D-019
status: implemented
date: 2026-12-20
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Default status, rights and override behavior of a linked application account over its lifecycle"
supersedes: []
superseded-by: []
amends: []
amended-by: ["D-054"]
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-019 -- Keep account status, rights and overrides under explicit defaults

## Context and Problem Statement

A local application account can be linked to SCIM Users of several sources.
Each source contributes rights through its group memberships, and one source
can lead the account status. Over the life of the account the status source
can omit or remove `active`, a link can be detached without a SCIM DELETE, a
mapping can be withdrawn, and an administrator of the application can set a
local status. SCIM defines `active` as the administrative status of the User,
but says nothing about the local account a provider derives from it.

Which default does the provider apply in each of these situations, and which
of them can a host change?

## Decision Drivers

- No account becomes usable by accident: a missing value never activates.
- Linking or relinking never changes an existing account as a side effect.
- Each source withdraws only what it contributed; rights the application
  assigned itself stay.
- A local decision of the application outlives SCIM updates, restarts and
  retries until the application ends it.
- Each default can be changed explicitly per mapping generation, never by a
  request.

## Considered Options

- Conservative defaults per situation, each configurable in the account policy
- Treat a missing or removed `active` as active and rebuild the account from
  the remaining sources
- Leave every situation to the host without a provider default

## Decision Outcome

Chosen option: "Conservative defaults per situation, each configurable in the
account policy", because each default keeps the account in the state that
cannot grant access by surprise, and a host can still choose another behavior
for its mapping generation.

The provisions of this decision, with their `ScimAccountPolicy` member:

- A newly created account whose leading source supplied no `active` starts
  inactive (`NewAccountActive`, default false).
- Linking an existing account to a leading User without `active` keeps the
  account's administrative status (`ExistingAccountActive`, default null).
- Removing a previously supplied `active` keeps the last desired status
  (`RemovedActiveStatus`, default null).
- Losing the leading link while status management continues deactivates the
  desired status (`LostLeaderStatus`, default false); no other source becomes
  leader automatically.
- A source that sends `active: false` pauses its own rights contributions
  (`PauseWhenInactive`); a later removal of `active` keeps the pause
  (`RetainPauseWhenMissing`); a source that never declared `active` still
  contributes (`IncludeWhenMissing`).
- Detaching a link without a SCIM DELETE withdraws that link's rights
  contributions, keeps the existing profile values and lifecycle markers, ends
  the link's maintenance of its fields, and does not relink automatically
  (`AutomaticallyRelink`, default false).
- Withdrawing a mapping or a field in a new generation withdraws its own
  rights contributions, keeps the current local values and ends their
  maintenance; when status management ends, the last valid desired status is
  handed over.
- A local status override set with `SetStatusOverrideAsync` stays in effect
  until the application releases it. An explicit expiry is optional; neither a
  SCIM update, a restart, a retry nor a mapping change ends it.
- A security lock reported by the host takes precedence over any activation.

### Consequences

- Good, because missing data never activates an account and never removes
  rights the application assigned itself.
- Good, because each source's withdrawal is bounded to its own contributions.
- Good, because the SCIM User keeps exactly what its source supplied; local
  decisions live on the account and do not change the resource or its ETag.
- Bad, because an account created from a source that never sends `active`
  stays inactive until the host sets `NewAccountActive` or an override.
- Bad, because a lost leader deactivates the account even when another source
  is still linked; the host has to name a new leader explicitly.

### Confirmation

Checks already performed by the account specification, which every adapter
test project runs against its engine:

- `ScimAccountDeletionSpecification.LeadingSource`: deleting the leading
  source deactivates the account, keeps the local grant, the lock and the
  local status override, and keeps the rights of the other sources.
- `ScimAccountProjectionSpecification.Status`: sources that change under a
  local override keep local rights and the contributions of other sources, and
  an approved generation replaces the released grants and hands over the
  status.
- `ScimAccountProjectionSpecification.Expiry`: an override with an expiry
  stops at its expiry without another SCIM write, and not before.
- `ScimAccountProjectionSpecification.Detach` and `.Unbound`: an explicit
  detach stops the effective state of an automatically linked account, and the
  detached link stays detached without an account after a restart.

- `ScimAccountProjectionSpecification.Defaults`: a new account whose leader
  supplied no `active` is desired inactive, an existing account linked
  without `active` keeps its administrative status in both states, and a
  leader that removes `active` keeps the last desired status in both states.
- Counter-probes, 2026-12-17: changing any of the defaults of
  `NewAccountActive`, `ExistingAccountActive` (to true or false),
  `RemovedActiveStatus` (to true or false) or `LostLeaderStatus` (to null)
  fails at least one test of the account specifications on SQLite, each three
  times.

## Pros and Cons of the Options

### Conservative defaults per situation, each configurable in the account policy

- Good, because every situation has a defined, documented outcome.
- Good, because a host can choose another outcome per generation without code.
- Bad, because the policy has many members a host has to understand.

### Treat a missing or removed `active` as active and rebuild the account from the remaining sources

- Good, because accounts become usable without any status source.
- Bad, because a source that simply omits `active` would grant access, and a
  detach or lost leader would let another source take over the status
  silently.

### Leave every situation to the host without a provider default

- Good, because the provider makes no assumption about the application.
- Bad, because every host would have to implement the same lifecycle rules,
  and a host that forgets one leaves the account in an undefined state.

## More Information

[D-054](D-054-route-every-input-channel-through-scim-as-a-configured-client.md)
amends this record: the multi-source use inside one tenant ends, and the
defaults above apply to links between separate inventories.

The behavior and its options are described in
[Link more than one source to an application account](../guides/account-links.md).
Deletion of the source User and the optional deletion marker are part of the
same guide.

### Re-evaluation Triggers

- A supported identity provider routinely omits `active` for users it expects
  to be usable.
- Hosts regularly need to hand the status to another linked source without an
  explicit decision.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner as four closed decisions
  of the project specification, on the status lifecycle, on detaching without
  a SCIM DELETE, on mapping removal and on the lifetime of a local override,
  before implementation.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the counter-probes of the account defaults.
- 2026-12-20: Amended by D-054. Account links now join SCIM Users of separate
  inventories only; several channels of one tenant write one User per person.

### Implementation References

- [src/Doka.Scim.Protocol/Accounts/ScimAccountPolicy.cs](../../src/Doka.Scim.Protocol/Accounts/ScimAccountPolicy.cs)
- [src/Doka.EntityFrameworkCore.Scim/Accounts/ScimAccountMapping.Lifecycle.cs](../../src/Doka.EntityFrameworkCore.Scim/Accounts/ScimAccountMapping.Lifecycle.cs)
- [src/Doka.EntityFrameworkCore.Scim/Accounts/ScimAccountMapping.Links.cs](../../src/Doka.EntityFrameworkCore.Scim/Accounts/ScimAccountMapping.Links.cs)
- [src/Doka.EntityFrameworkCore.Scim/Accounts/ScimAccountMapping.Takeover.cs](../../src/Doka.EntityFrameworkCore.Scim/Accounts/ScimAccountMapping.Takeover.cs)
- [src/Doka.EntityFrameworkCore.Scim/Accounts/ScimAccountRegistrations.cs](../../src/Doka.EntityFrameworkCore.Scim/Accounts/ScimAccountRegistrations.cs)
- [src/Doka.EntityFrameworkCore.Scim/Accounts/ScimAccountAdministration.cs](../../src/Doka.EntityFrameworkCore.Scim/Accounts/ScimAccountAdministration.cs)
- [tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Accounts](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Accounts)

### Sources

- [RFC 7643, section 4.1.1, Singular Attributes](https://www.rfc-editor.org/rfc/rfc7643.html#section-4.1.1) (primary source; retrieved 2026-10-24). `active` is the administrative status of the User, with its meaning left to the provider.
