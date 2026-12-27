# Resource writes

This reference describes how PATCH changes list entries, which selectors a
caller may use and how concurrent writes end. Preconditions are described in
[Entity tags and conditional requests](conditional-requests.md). A named client
can keep values it omits from a PUT, see [Keep values a client omits from a
PUT](../guides/put-rules.md).

## PATCH on list entries

For PATCH `replace`, the path determines which address fields a successful
operation changes. `addresses[type eq "work"].locality` changes the city on each
matching address. `addresses[type eq "work"]` replaces each matching address
with the supplied record.

The new record keeps that classification only when it includes `"type":"work"`.
Omitting an assigned writable street clears it and requires permission to change
that field.

A denied clear rolls back the complete PATCH. Unselected addresses retain their
values. [RFC 7644 section
3.5.2.3](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.5.2.3)

A `replace` on selected records of a complex list, such as `contacts[type eq
"work"]`, stores the submitted object in place of each selected record. As in
POST, PUT and a PATCH of the whole list, members the schema does not define are
ignored. A value left without any defined member, such as `{}`, and `null`
remove the selected records. A defined member of the wrong type returns HTTP 400
with `invalidValue`. [RFC 7644 section
3.1](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.1), [section
3.5.2.3](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.5.2.3)

A value selector such as `tags[value eq "old"]` selects elements of a
multi-valued attribute of simple values for every client. A selector on a
single-valued attribute returns HTTP 400 with `invalidPath`. [RFC 7644 section
3.5.2.2](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.5.2.2)

## Selectors on protected fields

A selector such as `contacts[type eq "work"].label` tests the stored
`contacts.type` and writes `contacts.label`. The caller needs field read access
for the list and the predicate path, and write access for the list and the
target. These grants are scoped to the current tenant, source and caller.

When a selector tests a never-returned or write-only field, a registered
`IScimProtectedPatchSelectorAuthority` approves the comparison for the specific
resource and path. The default denies this comparison. The host receives the
resource identity, schema and path and can make its decision without handling
the filter literal or stored value.

A protected parent and its tested child each need approval. For returnable
custom attributes kept in protected storage, the store checks the existing
`IScimCustomFieldDisclosure` policy. A denied selector returns HTTP 403 and
rolls back earlier operations in the same PATCH.

## Concurrent changes of a resource

Two PATCH, PUT or DELETE requests that change the same resource at the same time
are never merged from one loaded state. The second waits until the first has
committed and then works on the committed state: a PATCH that selects by value
selects from that state. A request whose `If-Match` carries the state before the
first change returns HTTP 412 and stores nothing, unless it is a [proven
repetition](conditional-requests.md#repeats-of-a-conditional-write) of a write
that already committed.

## Response to a PATCH

A successful synchronous PATCH returns HTTP 200 with the updated resource.
`ScimProvisioningAccess.PreferNoContentForPatch` answers with HTTP 204, no
content and no `Content-Length` header instead.

A request that names `attributes` still receives HTTP 200 with the selected
representation; `excludedAttributes` alone does not. The `ETag` of a 204
response is the one a GET of the same representation returns.
