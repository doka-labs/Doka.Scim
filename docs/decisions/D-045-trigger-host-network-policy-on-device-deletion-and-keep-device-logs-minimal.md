---
id: D-045
status: implemented
date: 2026-12-26
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "What a device deletion triggers in network access, and how the provider meets the RFC 9944 recommendation to encrypt logs"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-045 -- Trigger host network policy on device deletion and keep device logs minimal

## Context and Problem Statement

RFC 9944 section 8.2 says that deleting a device object signals that the
application no longer expects the device on the network. Whether to revoke
access is strictly up to the server and its back end policy. The section says
that it is RECOMMENDED that SCIM delete operations trigger a workflow in
accordance with local network policy. Section 8.6 says SCIM logs SHOULD be
encrypted on disk and in transit, because they reveal which devices are on a
network. The provider is a library: it does not own the network, the log files
or the log transport. It does own its EF journal, which records every committed
Device and EndpointApp change in the host database and so also reveals which
devices exist.

What does a device deletion trigger, and how does the provider address log
encryption?

## Decision Drivers

- A deletion triggers the host's network policy, as recommended, without
  claiming a revocation that was not proven.
- The provider withdraws only network contributions it owns; access granted
  independently stays.
- The provider keeps device attribute values out of its log files and unreadable
  in its journal. The host remains responsible for log storage and transport, and
  for access to the database.

## Considered Options

- Trigger the host's policy with evidence of the withdrawal, encrypt the device
  paths and values in the provider's journal, and minimize log content while the
  host encrypts logs
- Delete the record only and leave network effects and logs to the host

## Decision Outcome

Chosen option: "Trigger the host's policy with evidence of the withdrawal,
encrypt the device paths and values in the provider's journal, and minimize log
content while the host encrypts logs", because only the host knows its network and its logging
pipeline. The provider still makes sure that every deletion reaches that policy
and leaves an auditable trace.

The provisions of this decision are:

- Each device deletion passes an intent with device ID, revision and operation
  to a registered `IScimDeviceDeletePolicy` for its tenant, source, service,
  destination and collection. The policy withdraws the provider's own
  contribution with durable evidence or declares a qualified "no further
  effect". It can also hand the withdrawal to an independent backend through
  durable delivery. A missing policy or decision is recorded as
  `device-unassessed`; missing evidence is never treated as a successful
  revocation.
- The deletion never disconnects the device universally and never touches
  local or foreign rights that the provider did not contribute.
- The provider encrypts two columns of a journal entry of a Device or an
  EndpointApp with ASP.NET Core Data Protection before the entry is stored: the
  changed paths (`ChangedAttributes`) and the released values
  (`ReleasedValues`). RFC 9944 section 8.6 asks this for logs on disk, and the
  journal is a log the provider owns. Readers of the journal decrypt both
  through the same protector.
- The metadata that the provider uses to find, order and attribute an entry
  stays readable in the database. It includes tenant, source, resource ID and
  type, actor, operation, revisions and time. Whoever can read the table
  therefore learns that a Device exists and who changed it.
- The host protects that metadata. It limits who can read the database, encrypts
  the connection to it, and encrypts the database storage and its backups. The
  provider cannot verify any of this.
- The provider's own logs and audit observations carry no device attribute
  values. Encryption of logs on disk and in transit is the host's duty under its
  logging infrastructure. The guides ask hosts to apply it, including to
  collectors that receive SCIM activity.

### Consequences

- Good, because every deletion reaches the host's network policy with a
  journal trace.
- Good, because independently granted network access is not removed by
  mistake.
- Bad, because without a registered policy no network effect happens; the
  deletion is only recorded as unassessed.
- Bad, because log encryption depends on the host's infrastructure, which the
  provider cannot verify.
- Bad, because reading device entries of the journal needs the Data
  Protection key ring.
- Bad, because the encrypted columns alone do not hide which devices exist from
  someone who can read the database or a backup.

### Confirmation

Checks already performed by the test suites:

- `ScimDeviceDeletePolicySpecification` withdraws only the owned contribution
  with its policy proof for local and shared mappings. It does not claim another
  collection that uses the Device schema. It stages withdrawals under an
  explicit collection route and covers the independent backend path.

- `ScimDeviceJournalProtectionTests` finds no device path or value in clear text
  in the two encrypted columns of a Device or an EndpointApp. The metadata of a
  Device entry stays readable. An authorized journal read returns the decrypted
  paths and values, and the paths and values of user entries stay readable.

Outside the provider: access to the database, its encrypted storage, connection
and backups, and encrypted log storage and transport are proven in the
qualification of each deployment.

## Pros and Cons of the Options

### Trigger the host's policy with evidence of the withdrawal, encrypt the device paths and values in the provider's journal, and minimize log content while the host encrypts logs

- Good, because responsibilities follow ownership of network and logs.
- Good, because the host receives a durable intent per deletion and the
  provider records whether it was assessed.
- Bad, because a secure result requires host configuration.

### Delete the record only and leave network effects and logs to the host

RFC 9944 section 8.2 leaves revocation strictly to the server and its back end
policy. A provider can therefore treat a device deletion as a pure data
operation and log it like any other resource.

- Good, because the provider needs no policy contract and no extra state, and
  hosts observe deletions through the journal or events they already consume.
- Bad, because the RECOMMENDED workflow trigger of section 8.2 would not exist.
  Nothing records whether a deleted device was ever assessed. A forgotten device
  then keeps its network access silently.
- Bad, because device attribute values in ordinary log lines would reveal
  which devices are on the network, which section 8.6 warns about.

## More Information

The setup is described in
[Decide network access when a Device is deleted](../guides/device-deletion.md)
and [Admit EndpointApps at control and telemetry services](../guides/endpoint-services.md).

### Re-evaluation Triggers

- A supported deployment needs a default network effect without a host
  policy.
- A logging standard lets a library enforce encryption of its log sinks.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: It records readings of RFC 9944 sections 8.2 and 8.6 that the
  owner accepted as decisions of the project specification before
  implementation.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-20: The context names the provider's own EF journal as a log under RFC
  9944 section 8.6.
- 2026-12-20: The provider encrypts the journal entries of Device and
  EndpointApp resources with Data Protection, as RFC 9944 section 8.6 asks for
  logs. The code and its test are pending.
- 2026-12-21: The encryption of Device and EndpointApp journal entries is
  implemented with its tests.
- 2026-12-21: The note on log encryption names it as a duty of each deployment,
  not a pending provider check.
- 2026-12-24: The chosen option names the encrypted journal. A test proves it
  for EndpointApp entries too.
- 2026-12-26: The record names the two encrypted columns, the metadata that
  stays readable and the duty of the host to protect it. The code is unchanged.

### Implementation References

- [docs/guides/device-deletion.md](../guides/device-deletion.md)
- [tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Devices/ScimDeviceDeletePolicySpecification.cs](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Devices/ScimDeviceDeletePolicySpecification.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Credentials/ScimDeviceJournalProtectionTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Credentials/ScimDeviceJournalProtectionTests.cs)

### Sources

- [RFC 9944, section 8.2, Object Deletion](https://www.rfc-editor.org/rfc/rfc9944.html#section-8.2) (primary source; retrieved 2026-10-24). Revocation is up to the server and its back end policy, and it is RECOMMENDED that delete operations trigger a workflow according to local network policy.
- [RFC 9944, section 8.6, Logging](https://www.rfc-editor.org/rfc/rfc9944.html#section-8.6) (primary source; retrieved 2026-10-24). Logs SHOULD be encrypted on disk and in transit.
