# Handle members a client sends outside the schema

A SCIM request can carry a member that no schema of the resource type defines,
such as `ExternalMail` inside an element of `emails`. RFC 7644 lets the service
provider ignore content it does not accept, and Doka.Scim does so by default.
This guide shows how a host finds such members and refuses them for a
connection. It also shows how to map them to an attribute for one named client.
[RFC 7644 section 3.3](https://www.rfc-editor.org/rfc/rfc7644#section-3.3), [RFC
7643 section 2](https://www.rfc-editor.org/rfc/rfc7643#section-2)

A member agreement is meant for a client that cannot change what it sends. Other
clients use one of the conforming ways in the first section.

## Send an additional value within the schema

A client that needs to send an additional email address, for example an external
one, has two conforming ways:

- Send another element of `emails` with a type of its own, such as
  `{"value":"ada@partner.example","type":"external"}`. The provider accepts type
  values beyond `work`, `home` and `other` and stores them as sent. A search or
  PATCH can select the element with `emails[type eq "external"]`.
- Define an extension schema with an attribute such as `externalEmail` in the
  host and add it to the resource type with `ScimSchemaExtension`. The client
  then sends the attribute under the schema URN.

Check first that the client can send the value:

- Microsoft Entra ID maps emails by type. Its documentation shows
  `emails[type eq "other"].value` beside `emails[type eq "work"].value`. It also
  describes custom attributes of an extension schema; outside the application
  gallery they hold a single simple value. [Entra SCIM
  tutorial](https://learn.microsoft.com/en-us/entra/identity/app-provisioning/use-scim-to-provision-users-and-groups),
  [Entra attribute
  mappings](https://learn.microsoft.com/en-us/entra/identity/app-provisioning/customize-application-attributes)
- Okta sends emails as a list and distinguishes them by `type`. An administrator
  adds further attributes in the Profile Editor. The documentation names only
  `work` and `home` as examples, so test another type with your Okta
  integration. [Okta SCIM
  FAQ](https://developer.okta.com/docs/concepts/scim/faqs/), [Okta attribute
  mappings](https://developer.okta.com/docs/guides/scim-provisioning-integration-connect/main/)

[RFC 7643 section
4.1.2](https://www.rfc-editor.org/rfc/rfc7643.html#section-4.1.2), [RFC 7643
section 3.3](https://www.rfc-editor.org/rfc/rfc7643.html#section-3.3)

## Find ignored members in the log

A POST, PUT or PATCH whose body carries an undefined member is processed
without it. The provider logs event 4030 at warning level with the member's
path, such as `emails.ExternalMail`, the resource type, the client and the
tenant and source. It logs each name once per client, resource type, tenant
and source for the lifetime of the host, and at most 4096 names in total. The
log never contains the member's value, and a name that is not a valid
attribute name is not logged. Bulk operations and accepted asynchronous
requests are checked the same way. Keys that a PATCH without a path accepts,
such as an attribute qualified by its schema URN or `name.givenName`, are
defined members.

## Refuse undefined members on a connection

Set `RejectUnknownMembers` on the `ScimProvisioningAccess` of a connection to
refuse such requests:

```csharp
return new ScimProvisioningAccess(scope, serviceBase, canReadSchema, canReadField, canWriteField)
{
    RejectUnknownMembers = true,
};
```

The provider then answers HTTP 400 with `scimType` `invalidSyntax` and names
up to three of the members in the detail, without their values. In a Bulk
request the operation fails with the same error and the other operations
proceed by their own results. Members that a member agreement maps are not
undefined and are accepted.

## Map a member for a named client

A `ScimMemberAgreement` maps undefined members of one client to attributes of
one resource type. It uses the same `IScimClientAgreementAuthority` as the
[duplicate agreements](json-duplicate-agreements.md): `IdentifyClient` names
the client in an authorized tenant and source, and `RecordUse` receives the
agreement and the number of mapped members, never the values.

```csharp
services.AddSingleton<IScimClientAgreementAuthority, ApplicationClientAuthority>();
services.AddSingleton(new ScimMemberAgreement(
    tenantId: "example", sourceId: "idp", clientId: "partner-feed",
    resourceType: ScimIdentityResourceTypes.User, version: "2026-12",
    members: new Dictionary<string, ScimMemberTarget>
    {
        ["emails.ExternalMail"] = ScimMemberTarget.Element(
            "emails", new Dictionary<string, string> { ["type"] = "external" }),
    }));
```

The key names the member as event 4030 reports it: Use `member` at the root of
the resource and `parent.member` inside the objects of a complex attribute. For
a member of an extension, qualify the same form with the schema URN, such as
`urn:example:scim:schemas:extension:contact:1.0:User:legacyCode`. A member of an
extension is found inside the extension object. It is also found as a key that
names it with its URN, as a PATCH without a path may send it. An unqualified
name never names a member of an extension, because RFC 7644 resolves it in the
base schema. A key that names an attribute the schema defines is refused when
the agreement is created. Two target forms exist:

- `ScimMemberTarget.AttributePath(path)` moves the value to a writable,
  single-valued simple attribute, for example
  `urn:example:scim:schemas:extension:contact:1.0:User:externalEmail`. The
  extension schema is added to `schemas` when the request does not list it.
- `ScimMemberTarget.Element(attribute, fixedValues, valueAttribute)` makes the
  value a sub-attribute of an element of a writable multi-valued attribute. The
  attribute belongs to the base schema or to an extension, qualified by its URN.
  The fixed sub-attributes identify the element, such as `type` `external`, and
  must be writable text sub-attributes. `valueAttribute` names the writable
  sub-attribute that receives the value; it is `value` unless the attribute has
  none, such as `streetAddress` of `addresses`. A request that already sends the
  agreed element without that sub-attribute gets the value added to it.

The authority is asked only while at least one member agreement is
registered, so a host without member agreements sees no additional calls.

An agreement whose member or target cannot be used fails when it is created, so
the host does not start with it. Two agreements for one client and resource type
in the same tenant and source stop the host while it maps the provider's
endpoints. The exception names the client and the resource type. An agreement
registered with a scoped or transient lifetime can still become ambiguous after
that check. Every request of that client for the type is then refused with HTTP
503 until the host removes one of them.

### Check where the agreement applies

The mapping runs before any authorization or validation reads the request. Field
grants, protected selectors and the rule that keeps filters on personal data out
of URLs therefore judge the target, not the member.

| Request | Effect |
|---|---|
| POST, PUT | The member is moved to its target. A member that carries different values, or a target that already holds a different value, returns 400 `invalidValue`. |
| PATCH with a path | `emails.ExternalMail`, `emails[type eq "work"].ExternalMail` and `ExternalMail` address the target. For an element target, `add` and `replace` set the receiving sub-attribute of the agreed element and create the element when it does not exist yet. Its other sub-attributes stay. `remove` removes the receiving sub-attribute, and the element with it when only the identifying values remain. Several members can therefore share one element, such as the street and the city of one address. |
| PATCH without a path or on the parent | A member inside the value is moved to its target. An operation without a path whose value carried only agreed members is dropped. |
| Bulk | Each operation is mapped for its resource type before the request is planned, so an agreed member in a PATCH path counts like its target. A mapping error fails only its operation. `RecordUse` is called while the request is planned, so it also counts mapped operations that later fail or do not run because of `failOnErrors`. |
| Asynchronous requests | The accepted request is stored mapped, with the carriers it records. Before it runs, the provider checks that the client and the agreement it was accepted under still hold, with its version and members. Otherwise the run completes with 403. |
| `filter` | The member becomes its target. For an element target, `emails.ExternalMail eq "x"` becomes `emails[type eq "external" and value eq "x"]`, with the receiving sub-attribute in place of `value`. Every operator keeps its meaning on the target: `pr` and `ne` match only a resource whose target has a value, as for any attribute, and `not (... eq ...)` also matches a resource without it. Members of one agreed element joined by `and` become one element filter, so `ExternalStreet eq "a" and ExternalCity eq "b"` has to hold for the same address. A filter that combines the member with other sub-attributes inside one element filter returns 400 `invalidFilter`. |
| `attributes` | The member selects its target, or the whole multi-valued attribute for an element target. |
| `excludedAttributes`, `sortBy` | Mapped for an attribute target. For an element target they return 400 `invalidValue`, because only a whole attribute can be removed or sorted by. |

Creating a missing element is a deviation from RFC 7644 section 3.5.2.3, which
answers a selector without a match with `noTarget`. It applies only to the
operations an agreement wrote. An operation of the client keeps the RFC
behavior, also when it sends the provider's internal mark itself. Security
events carry only RFC 7644 operations: an operation that created the element is
published as the `add` of the whole element. One that removed it is published as
the `remove` of the element, and any other as the `replace` or `remove` of the
receiving sub-attribute.

By default responses show only the defined attributes, so the client sees
the target instead of its member. The journal, security events and responses
to other clients always do.

### Show the client's members in responses

A client that reads its resources back and compares them, or that sends the read
representation back with PUT, needs to see its own members. Okta, for example,
updates a user by reading it with GET and sending the changed body with PUT.
Without its members such a client may send them again on every synchronization.
Or it sends the target it read together with its changed member and gets 400
`invalidValue`. Set `MirrorInResponses` on the agreement for such a client:

```csharp
services.AddSingleton(new ScimMemberAgreement(/* as above */) { MirrorInResponses = true });
```

Every response to that client then shows the member where the client sent it and
hides the target. This covers a single resource, the response to a write, a
search page, a Bulk response and the completion of an asynchronous request.
Other clients keep the defined attributes. Such a response deviates from the
schema that `/Schemas` publishes, because no schema defines the member. In
detail:

- An attribute target is shown as the member, and an extension that holds
  nothing else disappears from the resource and from `schemas`.
- The agreed element of an element target is hidden. Its member appears in the
  element in which the client sent it. With each write the store records a keyed
  fingerprint of that element, not a copy of it. It therefore does not hold a
  second copy of personal data.
- When another client changed or removed that element, the member appears in
  an element of its own, `{"ExternalMail": "..."}`. Sending it back keeps the
  value.
- A PUT of the client, or a PATCH that replaces such a list, keeps the other
  sub-attributes of the hidden agreed element. An example is a `display` another
  client set. When the client removes its member, the element goes only if
  nothing but its identifying values would remain. A `primary` the client sets
  on one of its elements moves `primary` from the hidden element.
- Moving a member to another element, without any other change, is a change
  of the resource: its version advances.
- Each mirrored representation has an entity tag of its own.
- Only a target the client may read is shown as a member.

The store records the carriers in the table `ScimMemberCarriers`, which every
host migrates with the SCIM store. It keys the fingerprints with a key in
`ScimIndexKeyEnvelopes` that Data Protection wraps; an ephemeral Data Protection
provider is refused. A host with its own resource store implements
`IScimMemberCarrierStore`; a mirroring agreement without one stops the host when
it maps the endpoints.

When that key is missing while carriers exist, requests under the agreement
answer 503 until it is
[restored](protect-stored-data.md#keep-the-operational-index-keys).

A cursor of a search that an agreement mapped is bound to the agreement's
members and targets. When they change between two pages, the next page answers
400 `invalidCursor`; a changed version alone keeps the cursor valid.

Changing the members or the version of an agreement changes its fingerprint.
Queued asynchronous work that was accepted under the earlier agreement then
completes with 403 instead of running under the new one.

The first write of the client under the changed agreement removes the carriers
of members it no longer contains. Removing them alone is no change of the
resource, so its version stays.
