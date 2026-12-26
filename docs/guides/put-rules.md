# Keep values a client omits from a PUT

A PUT replaces the resource: an optional read-write attribute the body leaves
out is removed. A client that manages only part of a resource would remove what
it never knew. For such a client, return a `ScimPutPolicy` in the
`ScimProvisioningScope` of its provisioning access:

```csharp
var policy = new ScimPutPolicy(
    userType,
    "hr-feed-v3",
    [
        new ScimPutRule(userSchema, "nickName"),
        new ScimPutRule(userSchema, "title", JsonSerializer.SerializeToElement("Staff")),
        new ScimPutRule(enterpriseSchema, "manager.value"),
    ]);

var scope = new ScimProvisioningScope(tenantId, sourceId, clientId, putPolicy: policy);
```

## Define the rules

Each `ScimPutRule` names one attribute by schema URN and name, or one
sub-attribute of a single-valued complex attribute as `parent.child`. A rule
without a default keeps the stored value when the body omits the attribute. A
rule with a default stores that default instead. An omitted attribute with no
rule is removed, so the policy never turns a PUT into a PATCH.

A default takes precedence over the stored value. One attribute accepts one
rule. A rule for a complex attribute and a rule for one of its sub-attributes
conflict.

The constructor throws `ArgumentException` for a rule that names a required,
read-only, immutable, write-only or unknown attribute or `schemas`. The same
applies to a sub-attribute of a multi-valued attribute and to an attribute a
second rule already covers. It also throws this exception for a default its
attribute would not accept from a client, including a member the schema does not
define.

## Assign the policy to a caller

The rules apply to the authenticated caller of the operation and to the tenant,
source and resource type of the scope that carries the policy. Decide this from
the authenticated caller. A header, a user agent or a missing mapping does not
show what a client manages. A policy compiled for another resource type changes
nothing.

Compile the policy when the host starts and reuse the instance. Each replacement
reads the policy from the scope its authorization returned. Replacing the rules
changes no stored resource: the new rules take effect with the next authorized
PUT of each resource.

An asynchronously accepted replacement uses the rules in the scope of the
`ScimAsyncGrant` that authorizes its execution, like the access rights of that
grant. Rules replaced between acceptance and execution therefore apply in their
new form.

## Check values, clears and grants

A value in the body always takes precedence over a rule. This includes `false`,
`0` and an empty string. An explicit `null`, or `[]` for a multi-valued
attribute, clears the stored value and the rule does not restore it.

A default is written like a value the client sends. It needs the caller's write
grant for that attribute and passes the validation of the complete replacement.
Without the grant the PUT fails with HTTP 403 and changes nothing. A
preservation rule needs no write grant because it changes nothing.

## Trace the applied rules

Give every rule set its own `Generation`. When a committed replacement took at
least one value from a rule, the provider writes log event 1647 in category
`Doka.Scim.Provisioning` at Information level.

The entry names the resource type and ID, tenant, source, actor, the generation
and the attributes the rules supplied. It contains no attribute values. A
replacement that supplied every named attribute itself, cleared it explicitly or
failed writes no entry.
