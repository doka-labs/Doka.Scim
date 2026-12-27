# Activate the Entra profile of a connection

Select the profile with `CompatibilityProfile = ScimCompatibilityProfile.Entra`
on the client's `ScimChannel`; the access resolver cannot select it. Bind the
connection to a tenant, provisioning source and stable credential-independent
connection ID using the application's authenticated configuration. An Entra
grant uses the actor ID as its connection ID by default. Use
`scope.WithEntraConnection(connectionId)` before constructing
`ScimProvisioningAccess` to supply a separate stable ID. Register the relational
store with `AddScimResourceStore<TContext>()` and an application implementation
of `IScimEntraProfileAuthority`. The latter authorizes configuration changes and
diagnostic identifiers and supplies the client-safe detail text of a write
conflict. The status and error type of a write conflict are fixed by the
provider.

Before you activate, list every client and job that writes to the same tenant
and source. After the activation the two [rules](#check-the-enforced-rules) also
apply to their writes, whatever profile they use. A write that worked before can
then receive 409 for a group name in use or 400 for a second work email. Move a
client that depends on such data to a source of its own first.

Call `EfScimEntraProfiles<TContext>.ChangeAsync(scope, connectionId,
expectedRevision, true, cancellationToken)` from the application's authorized
administrative service. Use `GetRevisionAsync` to read the current authorized
revision, which starts at zero. An unsuccessful inventory check returns
`Accepted = false` and the current revision. Inspect the released resource IDs
and rule names after checking the administrator's object and field grants. Both
an empty diagnostic list and a refused activation are possible when conflicts
exist beyond those grants. The prior active bindings and resource revisions are
retained.

The scan checks canonically equivalent Group display names in the source and
multiple assigned User email addresses with the work type. Correct the affected
groups or users through the ordinary resource service or HTTP provisioning APIs.
Retry using the returned revision. Once active, these invariants cover other
clients and local writers to the same inventory. Deactivation applies to the
selected connection and preserves other active bindings. The operation has no
resource-cleanup effects.

The work email check follows the core User schema for both activation and
subsequent writes. For example, an `Employee` resource at `/Employees`
using that base schema is checked as well. A separate extension can define
its own `emails` collection. Its entries are outside this core field rule.

`IsActiveAsync` and `GetRevisionAsync` check the host's management grant
for the requested connection before reading the database and again before
returning the result. If the grant is withdrawn during the read, both
methods raise a SCIM error with status 403.

## Check the enforced rules

The matrix lists what an active binding enforces in its inventory, which is one
tenant and one provisioning source. Equal values in another source or tenant
never collide, and each source is activated and deactivated on its own.

| Rule | Checked resources | Attribute | Values treated as equal | Conflict | Write error |
|---|---|---|---|---|---|
| `GroupDisplayName` | Group resources of the inventory | `displayName` | Unicode canonical caseless match: canonically equivalent sequences and full case folding are equal (`Team` and `TEAM`, the sharp s and `SS`, composed and decomposed accents). Accents, compatibility forms such as full-width letters, and trailing spaces stay distinct. | Two groups with equal names | Status 409, `scimType` `uniqueness` |
| `UserWorkEmails` | Resources whose base schema is the core User schema | `emails[].type` together with an assigned `emails[].value` | The type label matches `work` by the same caseless match (`work`, `WORK`). The addresses are not compared. | More than one such entry on one user | Status 400, `scimType` `invalidValue` |

| Situation | Result |
|---|---|
| Activation while the scan finds a conflict | No SCIM error. `Accepted = false`, the revision and the stored resources are unchanged. The result names the rule and the resource ID of each conflict the administrator may inspect. |
| Create, replace or patch that would violate a rule of an active inventory | The request is rejected without effect. The provider sets the status and `scimType` of the rule, see the column Write error. A group name held by another group is a value already in use (RFC 7644 sections 3.3 and 3.12). Several work addresses are a defect inside the submitted resource. `IScimEntraProfileAuthority.DescribeWriteConflict` supplies only the `detail` text; when it returns `null` the detail is `The resource conflicts with a rule of the active compatibility profile.` |
| The same write as a part of a Bulk request | The part carries the error of its rule as its own status and response. The other parts keep their results. A part can conflict with an earlier part of the same request, and nothing of a rejected part is stored. Parts after the `failOnErrors` threshold are answered with status 424. |
| The same write accepted for asynchronous execution | Acceptance does not evaluate the rules. The write is checked when it runs, and its completion carries the error of the rule. |
| Rule conflict on a provider that has no `IScimEntraProfileAuthority` registered | Status 503 without `scimType`, detail `The compatibility conflict policy is unavailable.` Nothing is stored. Writes without a rule conflict are not affected. |
| Email list that repeats one type and address pair, also with different letter case | Rejected by schema validation before any profile rule, with or without an active binding: status 400, `scimType` `invalidValue`, detail `The resource does not satisfy its schema.` |
| Write that arrives after the inventory check of an activation | The write waits for the activation and is then rejected with the error of its rule; the activation is accepted. |
| Activation that arrives while a conflicting write is pending | The activation waits for the write, finds it in its scan and is not accepted; the write succeeds. PostgreSQL differs for the first activation of an inventory only. The activation is accepted and the pending write fails without effect with status 503. The detail is `The provisioning inventory is busy.` A repeated write is then rejected with the error of its rule. |

The profile adds no uniqueness rule for `members.type` of a Group or
`groups.type` of a User. A group keeps several members of type `User`, and a
user keeps several `direct` memberships. A user with one work address passes
both the scan and later writes. The user may have further entries of another
type, without a type, or with a work label but no address. Entries whose `type`
is missing or null are outside the rule in any number. Several such addresses,
also beside one work address, pass the scan and later writes. A null `type` is
stored as no type. Several entries of another type such as `home` pass as well.
Outside an active inventory the general schema rules apply unchanged, so equal
group names are accepted there.

On a channel with this profile a search filter may also compare a sub-attribute
with `eq` after a value path. Entra uses `emails[type eq "work"].value eq
"ada@example.org"` when users are matched by email address. It selects the same
users as `emails[type eq "work" and value eq "ada@example.org"]`. Every other
channel receives HTTP 400 `invalidFilter`, because the filter grammar of [RFC
7644 section
3.4.2.2](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.4.2.2) does not
contain this form.

The two rules cover documented Entra interoperability cases. Entra addresses
email values through `emails[type eq "work"].value` and its documented requests
carry one work address. Entries without a type are therefore left to the general
schema rules. [Microsoft Entra SCIM endpoint
tutorial](https://learn.microsoft.com/en-us/entra/identity/app-provisioning/use-scim-to-provision-users-and-groups)

On a channel with this profile a PATCH may name the manager of a user in the
forms of Entra. The path and the value can be combined as Entra sends them:

| Form | Example |
|---|---|
| Path without the schema URN | `"path": "manager"` |
| List with one manager object | `"value": [{"value": "<id>", "$ref": "<URI>"}]` |
| Plain identifier | `"value": "<id>"` |

The provider stores the complex `manager` of [RFC 7643 section
4.3](https://www.rfc-editor.org/rfc/rfc7643.html#section-4.3). A plain
identifier replaces the whole manager and clears a stored `$ref`. Without the
write right for `manager.$ref`, a channel that would clear one receives HTTP
403. A channel that may neither read nor write `manager.$ref` always receives
HTTP 403 for a plain identifier. A list with several entries receives HTTP 400
`invalidValue`. POST and PUT accept only the RFC form. Every other channel
receives HTTP 400 for these forms.
