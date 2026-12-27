# Attribute values

This reference describes how the provider reads extension names and which
attribute values it changes, checks or claims when it stores a resource.

## Extension schema URNs

A schema URN is the prefix of an attribute name. On its own it names no
attribute. An entry in `attributes` or `excludedAttributes` that consists only
of an extension schema URN therefore selects and removes nothing. The other
entries of the list apply. An entry that has an effect names the attribute, as
in
`excludedAttributes=urn:ietf:params:scim:schemas:extension:enterprise:2.0:User:department`.

A PATCH operation whose `path` is only an extension schema URN returns
`invalidPath`. An operation without a path writes an extension attribute when
the key in its value is the URN followed by the attribute name. [RFC 7644
section 3.10](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.10)

## Normalized values

Email values are canonicalized as RFC 7643 section 4.1.2 asks: an ASCII domain
part is stored and returned in lower case, so `BJensen@Mail.EXAMPLE.com` becomes
`BJensen@mail.example.com`. The local part keeps its spelling because RFC 5321
treats it as case-sensitive. A value without `@`, with an empty domain or with a
non-ASCII domain stays as submitted. A connection with the Entra compatibility
profile keeps email values exactly as sent. Microsoft asks SCIM applications not
to transform data received from Entra ID. An existing value also keeps its
spelling when a later PATCH changes another attribute.

[RFC 7643 section
4.1.2](https://www.rfc-editor.org/rfc/rfc7643.html#section-4.1.2), [Microsoft
Entra SCIM
guidance](https://learn.microsoft.com/en-us/entra/identity/app-provisioning/use-scim-to-provision-users-and-groups)

Instant messaging addresses in `ims` are stored and returned without whitespace
and in lower case, so ` Ada.L@Chat.Example ` becomes `ada.l@chat.example`. The
Entra compatibility profile keeps them as sent, for the same reason as email
values. [RFC 7643 section
4.1.2](https://www.rfc-editor.org/rfc/rfc7643.html#section-4.1.2)

A phone number that starts with `+` is stored and returned as its RFC 3966 `tel`
URI without separators, so `+1 (201) 555-0123` becomes `tel:+12015550123`. A
number without `+` stays as sent, because its form depends on a country the
provider does not know. The Entra compatibility profile keeps every number as
sent. [RFC 7643 section
4.1.2](https://www.rfc-editor.org/rfc/rfc7643.html#section-4.1.2), [RFC 3966
section 3](https://www.rfc-editor.org/rfc/rfc3966.html#section-3)

A `type` value that matches a declared canonical value in another case is stored
and returned in the declared spelling. Thus `WORK` becomes `work`. A type
outside the canonical values stays as sent.

A reference value, such as `profileUrl` or `photos.value`, is stored in its
normal form:

| Reference | Normal form | Example |
| --- | --- | --- |
| `http`, `https` | Scheme and host in lower case, no default port, no dot segments, escapes in upper case, escaped unreserved characters decoded | `HTTPS://Example.COM:443/a/../%7eada` becomes `https://example.com/~ada` |
| URN | Prefix and namespace in lower case, escapes in upper case and never decoded | `URN:Example:a%2cB` becomes `urn:example:a%2CB` |
| Other scheme | Scheme and host in lower case | `LDAP://Example.com/x` becomes `ldap://example.com/x` |
| Relative | As sent | `../Users/42` |

A reference that contains characters outside ASCII is refused with
`invalidValue`. Such a reference is an IRI; the client sends it percent-encoded.

Filters compare the normal forms. The Entra compatibility profile stores the
reference, like the `type`, as sent. [RFC 7643 section
2.4](https://www.rfc-editor.org/rfc/rfc7643.html#section-2.4), [RFC 3986 section
6.2.2](https://www.rfc-editor.org/rfc/rfc3986.html#section-6.2.2), [RFC 8141
section 3.1](https://www.rfc-editor.org/rfc/rfc8141.html#section-3.1)

## Language, locale and time zone

`preferredLanguage`, `locale` and `timezone` are checked for well-formedness. A
value that is absent from the IANA registries is accepted when its form is
valid, so new registry entries need no library update. A registered time zone
name is stored in its registered spelling; language values are stored as
received. A `locale` that repeats a variant or a singleton subtag, such as
`de-1901-1901`, returns `invalidValue`. `preferredLanguage` holds an
`Accept-Language` list, whose form allows such a tag, and accepts it. An
unregistered time zone name follows
the naming rules of the time zone database; a single component such as `Newzone`
is valid there. [RFC 5646 sections 2.2.5 and
2.2.6](https://www.rfc-editor.org/rfc/rfc5646.html#section-2.2.5), [RFC 7643
section 4.1.1](https://www.rfc-editor.org/rfc/rfc7643.html#section-4.1.1), [time
zone naming](https://data.iana.org/time-zones/theory.html#naming)

## Password in an Okta create request

A connection with the Okta compatibility profile ignores a `password` in a
request that creates a user and stores no password for the new user. This
applies to a single POST, a Bulk operation and an asynchronous request alike.
Okta sends this value in every create request, also when password sync is not
enabled, as a placeholder whose value is not relevant. A later PATCH or PUT that
sets `password` is stored as on any other connection. A channel that syncs real
passwords sets them this way. [Okta SCIM 2.0 protocol
reference](https://developer.okta.com/docs/api/openapi/okta-scim/guides/scim-20/)

## Unique device identifiers

The BLE and DPP device MAC addresses and the BLE identity resolving key (IRK)
are unique within a tenant. The schemas publish `deviceMacAddress` of the BLE
and DPP extensions and the BLE `irk` with `uniqueness: server`. The Ethernet
address for MAC Authenticated Bypass (MAB) keeps `uniqueness: none`, as RFC
9944 Table 5 defines it.

The store claims each assigned value in the resource transaction, across every
source and every collection based on the Device schema. A value another Device
of the tenant holds makes the write fail with HTTP 409 and `scimType`
`uniqueness`. Addresses compare case-insensitively and per attribute, so a BLE
address and an equal DPP address stay independent. Changing or deleting a Device
releases its claims. The primary key of the SCIM unique-attribute table enforces
each claim on every database engine. [RFC 9944 section
7.1.1](https://www.rfc-editor.org/rfc/rfc9944.html#section-7.1.1)

The IRK is compared by its 16 key bytes. The built-in codec accepts 32 ASCII hex
digits; a deployment with another agreed representation registers an
`IScimManufacturerIrkCodec`.

The store keeps the IRK in protected storage and claims a keyed tag of its
bytes. The tag key is an operational index key of the tenant, wrapped by the
host key ring that `AddScimProvider` registers. Without that registration a
write that assigns an IRK returns 503. The key of a tenant is committed before
the first write that assigns an IRK. Concurrent first writers therefore compare
their IRKs under one key, and the loser of an equal IRK receives 409. [RFC 9944
section 7.1.1](https://www.rfc-editor.org/rfc/rfc9944.html#section-7.1.1)
