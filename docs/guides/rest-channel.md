# Serve customer records through the REST channel

The REST channel serves the users and groups of a tenant in the customer's own
record format. Every request runs through the same SCIM operations, configured
channel, optional access resolver and field rules as SCIM over HTTP. The request
resolves its channel the same way: the channel whose caller match fits the
caller decides which operations and fields it may use. That channel must be
declared with `ScimChannelKind.Rest`; a REST request whose caller maps to a SCIM
or file channel receives 403, and the host logs the mismatch. Only the answer
format differs. [ADR
D-054](../decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md),
[ADR
D-057](../decisions/D-057-run-every-channel-through-one-scim-pipeline-without-http.md)

## Map the routes

`MapScimRest` maps two record routes below the channel prefix:

- `/{prefix}/users/{key}`
- `/{prefix}/groups/{key}`

The record routes accept GET, HEAD, PUT, PATCH, DELETE, POST and OPTIONS.
[RFC 9110 section 9.1](https://www.rfc-editor.org/rfc/rfc9110#section-9.1)
Each collection also has a list route, `/{prefix}/users` or
`/{prefix}/groups`; see [List records](#list-records).

- HEAD answers like GET, with the same header fields and no body.
- OPTIONS answers 204 with `Allow`, which lists the methods the caller
  may apply to the record: for an existing record each of GET, HEAD, PUT,
  PATCH and DELETE whose grant the caller holds, for a key of no record PUT
  and POST when the caller may create. The answer carries `Accept-Patch:
  application/merge-patch+json` only when it lists PATCH. A caller who
  cannot resolve the key receives the answer GET would give, such as 404.
  [RFC 5789 section 3.1](https://www.rfc-editor.org/rfc/rfc5789#section-3.1)
- CONNECT and TRACE receive 405 with the same `Allow` list.
- Any other method receives 501 without `Allow`. Method names are
  case-sensitive, so `delete` is an unknown method and deletes nothing. The
  same applies to the list routes.
  [RFC 9110 section 9.1](https://www.rfc-editor.org/rfc/rfc9110#section-9.1)
- A request without authentication receives 401. The `WWW-Authenticate`
  challenge comes from the host's authentication scheme.

PUT and POST take `application/json`. PATCH takes
`application/merge-patch+json`. Any other media type receives 415. A 415
to PATCH for its media type carries `Accept-Patch`. A `Content-Encoding` other
than `br`, `deflate`, `gzip` and `x-gzip` receives 415 with `Accept-Encoding`.

A PUT with a `Content-Range` header field receives 400. The channel has
no partial PUT. The same applies to a PUT through SCIM.
[RFC 9110 section 14.5](https://www.rfc-editor.org/rfc/rfc9110#section-14.5)

A host configures the channel with `ScimRestChannelOptions`. Each collection
is a `ScimRestResource`. It names an `ScimImportMap` for the record format,
the key field in the record and the SCIM attribute of the key. A group
collection may also name the field that lists its member keys.

The host must register the SCIM store with `AddScimResourceStore<TContext>()`,
which provides the idempotency store, data protection and the channels with
`AddScimChannels`. Without them the host fails at start.

## Resolve record keys

Each request resolves its key through the normal SCIM search with `eq` on
the key attribute. The search applies the channel's search grant and rate
budget.

- One match selects that resource.
- No match is 404 for GET, PATCH and DELETE.
- No match creates the resource for PUT and POST. This works only when the
  channel may create. Otherwise the answer is 404.
- Several matches receive 409.
- POST on a key that already matches receives 409 with `scimType`
  `uniqueness`, whatever its conditions say. A request that fails without its
  conditions ignores them.
  [RFC 9110 section 13.2.1](https://www.rfc-editor.org/rfc/rfc9110#section-13.2.1)

Two creations of the same key that run at the same time never store two
records. A creation claims its key in the store, and the store refuses a
second claim of the same key. The creation that loses answers as if it
had found the record of the winner:

- PUT replaces that record, after its conditions are evaluated against
  it. `If-None-Match: *` therefore receives 412.
- POST receives 409 with `scimType` `uniqueness`.

The claim covers the resource type, the SCIM key attribute and the key,
within the tenant and source. The first later change of the record
releases it. From then on the key search finds the record before any
creation.

A write that would change a field whose value a channel of a higher rank wrote
receives 409, and the record keeps the value. Over SCIM the same refusal
receives 403
([D-055](../decisions/D-055-resolve-concurrent-writers-by-a-configured-rank-per-field.md)).

A key field in the body must name the key of the route. Otherwise the
request receives 400.

Group members are listed by the keys of their users. Each member key
resolves through the key of the user collection. A key that matches no user
receives 400. Members the format cannot name, such as nested groups, are
kept when a request changes the member keys, even when the channel cannot read
them. A record omits the member list when the channel may not read it.

## List records

GET on `/{prefix}/users` or `/{prefix}/groups` lists the records of the
collection. The list runs as a SCIM search with cursor pagination, under the
channel's search grant and rate budget.
[RFC 9865](https://www.rfc-editor.org/rfc/rfc9865)

The answer is one JSON object:

- `records` holds the records of the page. Each record has the form GET
  returns for its key.
- `nextCursor` holds the cursor of the next page. The last page has none.

The query takes these parameters:

- A mapped customer field, named by its path joined with `.`, such as
  `name.first`, selects the records whose field equals the value. The
  comparison is the SCIM filter `eq` on the attribute of the field.
  Several fields are joined with `and`.
- `modifiedSince` selects the records modified after the given time. It
  becomes `meta.lastModified gt` and takes a date and time such as
  `2026-12-01T00:00:00Z`.
- `sortBy` names a mapped customer field to sort by. `sortOrder` is
  `ascending` or `descending`; without `sortBy` it receives 400.
- `count` sets the largest number of records on a page.
- `cursor` carries the `nextCursor` of the previous page.

Rules of the parameters:

- A field parameter needs the read grant of the channel on the attribute.
  An unknown field and a field the channel may not read both receive 400
  with the same detail.
- The value is read by the type of the SCIM attribute, so a Boolean
  attribute takes `true` or `false` and a number attribute a number. A
  field with a conversion receives the value as a JSON string and filters
  by the converted value.
- The comparison follows the attribute, as a SCIM filter does: `caseExact`
  decides the case, and a multi-valued attribute matches when one of its
  values matches.
- A complex field cannot be compared and receives 400. `sortBy` needs a
  single-valued field that is not complex; any other field receives 400.
- The list sorts by the stored SCIM value, not by the customer value. A
  field with a conversion therefore sorts in the order of its converted
  values.
- Without `sortBy` the records come in the order of their SCIM ids, which
  stays the same from page to page.
- A parameter given twice, any other parameter and a value the field
  cannot hold receive 400.
- A request for the next page repeats every parameter of the first page
  and adds the cursor. Another filter or sort with the cursor receives 400
  `invalidCursor`.
  [RFC 9865 section 2](https://www.rfc-editor.org/rfc/rfc9865#section-2)

The list route offers only equality. Comparisons, `contains` and `or` are
available through the SCIM search.

HEAD answers like GET without a body. OPTIONS answers 204 with
`Allow: GET, HEAD, OPTIONS`. Any other known method receives 405 with the
same `Allow`. A caller whose channel may not search the collection receives
404.

## Replace and patch records

PUT replaces the record. A record can express only the fields of its
format, so PUT replaces only those. It runs as a SCIM PUT of the stored
resource, in which the mapped fields take the values of the body:

- A mapped field the body lacks is removed.
- An attribute outside the record format keeps its value, even when the channel
  may write it or cannot read it. This includes attributes the schema returns
  only on request; the channel reads those it may read for the replacement. The
  answer shows no value outside the record format.
- The SCIM PUT applies the field rules of the channel
  ([D-054](../decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md)):
  an attribute the channel can read but not write keeps its value when the body
  lacks it, and a different value receives 403. An attribute the channel cannot
  see is ignored and keeps its value.
- Without conditions the SCIM PUT is bound to the version of the stored resource
  it carries over. A change in between receives 409.

PATCH applies a JSON merge patch to the record.
[RFC 7396](https://www.rfc-editor.org/rfc/rfc7396)

- A member with `null` removes the field.
- An object merges into the field it names.
- Any other value, including an array, replaces the field as a whole.
- A field, a list element type or the member list that the channel may neither
  read nor write receives the same 400 as an unmapped member. Nothing is
  changed, because a patch applies as a whole or not at all.
  [RFC 5789 section 2](https://www.rfc-editor.org/rfc/rfc5789#section-2)
- The key field may repeat the addressed key even when the channel cannot see
  its attribute.
- A field the channel may write but not read is changed. The answer does not
  show it.
- A member or list position the record format does not map receives 400,
  because the record cannot hold its value; `null` for it changes nothing.

A record format may map the `value` of a reference without its `$ref`, such as
only the id of a manager. When PUT or PATCH changes or removes that `value`, the
stored `$ref` is removed with it. The channel needs the right to write the
`$ref`; without it the request is refused and changes nothing. An unchanged
`value` keeps its `$ref`.
  The same holds for a PUT or POST body.
- A value that is no object, or an object in place of a list, where the
  record format keeps fields below it receives 400.
- A patch that is valid JSON but no object would replace the whole record
  with a value that is no record. It receives 422.
  [RFC 7396 section 2](https://www.rfc-editor.org/rfc/rfc7396#section-2),
  [RFC 5789 section 2.2](https://www.rfc-editor.org/rfc/rfc5789#section-2.2)
- A body that is no well-formed UTF-8 receives 400; a leading byte order
  mark is ignored.
  [RFC 8259 section 8.1](https://www.rfc-editor.org/rfc/rfc8259#section-8.1)
- A body that is no JSON receives 400. A PUT or POST body must be one
  JSON object; any other body receives 400.

## Convert field values

A record returns each mapped field with the stored SCIM value. A field with
a conversion in `ScimImportField` returns a value only when the field also
names `convertBack`. That function converts the stored SCIM value back to
the customer value for GET, the list and the answers of PUT, PATCH and
POST. Without `convertBack` the field is absent from returned records, but
a write still sets it. A `convertBack` that returns JSON null leaves the
field out. One that fails answers 500 without its error detail.

## Read problem details

Errors are problem details with the media type `application/problem+json`.
[RFC 9457](https://www.rfc-editor.org/rfc/rfc9457)

The members are `type`, `title`, `status` and `detail`. Most problems use
the type `about:blank` and the reason phrase of the status as the title.
[RFC 9457 section 4.2.1](https://www.rfc-editor.org/rfc/rfc9457#section-4.2.1)
A SCIM error keyword travels in the extension member `scimType`.
[RFC 7644 section 3.12](https://www.rfc-editor.org/rfc/rfc7644#section-3.12)
The idempotency problems have types of their own; see the problem types
of the idempotency key policy below.

## Send conditional requests

The channel evaluates `If-Match`, `If-None-Match`, `If-Modified-Since` and
`If-Unmodified-Since` itself, for the method of the REST request.
[RFC 9110 section 13](https://www.rfc-editor.org/rfc/rfc9110#section-13)

The `ETag` belongs to the customer record, not to the SCIM resource. It is
a strong tag derived from the bytes of the record. A group record lists
the keys of its member users, so its tag changes when a member's key
changes. Conditions compare this tag.
[RFC 9110 section 8.8.1](https://www.rfc-editor.org/rfc/rfc9110#section-8.8.1)

- GET, HEAD, PATCH and POST answers carry the `ETag` of the record they
  return.
- GET, HEAD, PATCH and POST answers of a user record carry `Last-Modified` when
  the host supplies a modification time for the representation. A time after the
  current time is sent as the current time. Such an answer sends a `Date` from
  the same reading of the clock. Group records carry none, because no
  modification time of the group covers its member keys. [RFC 9110 section
  8.8.2.1](https://www.rfc-editor.org/rfc/rfc9110#section-8.8.2.1)
- PUT answers carry no `ETag` and no `Last-Modified`. The stored record is
  a transformation of the PUT body, so a validator would wrongly claim that
  the client holds the new representation.
  [RFC 9110 section 9.3.4](https://www.rfc-editor.org/rfc/rfc9110#section-9.3.4)
- A GET or HEAD whose `If-None-Match` names the current tag receives 304
  without a body. Any other method receives 412 for it, including a PATCH
  that changes no mapped field.
  [RFC 9110 section 13.1.2](https://www.rfc-editor.org/rfc/rfc9110#section-13.1.2)
- `If-Modified-Since` applies to GET and HEAD only; a write ignores it.
  A group record has no modification time that covers changed member
  keys, so date conditions do not apply to it.
  [RFC 9110 section 13.1.3](https://www.rfc-editor.org/rfc/rfc9110#section-13.1.3)
- A write whose `If-Match` names an old tag receives 412.
- A host that requires `If-Match` answers 428 to a PUT, PATCH or DELETE of
  an existing record without it.
  [RFC 6585 section 3](https://www.rfc-editor.org/rfc/rfc6585#section-3)
- A key that selects no record has no representation. `If-Match: *`
  receives 412 and nothing is created. `If-None-Match: *` holds, so PUT
  and POST create the record.
  [RFC 9110 section 13.1.1](https://www.rfc-editor.org/rfc/rfc9110#section-13.1.1)
- A list carries no `ETag` and no `Last-Modified`. `If-None-Match: *`
  receives 304, and `If-Match` with a tag receives 412. `If-Match: *`,
  `If-None-Match` with a tag and date conditions change nothing. An invalid
  query and a missing search grant win over the conditions. The SCIM search
  answers the same way.

The conditions are evaluated after the key resolution, the authorization
and the checks of the media type, the content coding and the declared length,
and before the body is processed. A 415 or 413 therefore wins over a failed
condition. A key field, a member key or a body shape is checked only after the
conditions held.
[RFC 9110 section 13.2.1](https://www.rfc-editor.org/rfc/rfc9110#section-13.2.1)

When a write carries conditions, the SCIM write is bound to the version
that was evaluated. A change of the resource in between receives 412.

Without conditions, a merge patch of fields applies to the current state and
receives no 409 or 412. A PUT carries over the stored attributes outside the
record format. A change of the member keys of a group joins the member groups
read just before. Both SCIM writes are bound to the version read; a change in
between receives 409. [RFC 5789 section
2.2](https://www.rfc-editor.org/rfc/rfc5789#section-2.2)

Known limit of the derived validator: the SCIM write of a group is bound to the
version of the group, not to the member users. A member user's key can change
after the conditions held and before the group is written. The write still
succeeds, although the record tag the client named no longer matches. The next
GET returns the new tag.

## Send idempotency keys

POST requires the `Idempotency-Key` header field. The channel follows the
Internet-Draft draft-ietf-httpapi-idempotency-key-header-09. The draft is not an
RFC. [draft
09](https://datatracker.ietf.org/doc/draft-ietf-httpapi-idempotency-key-header/09/)

Format:

- The field is one structured field Item whose value is a String, such
  as `"8e03978e-40d5"`. The channel parses the whole Item. Parameters
  after the String are allowed and ignored.
  [RFC 9651 section 4.2.3](https://www.rfc-editor.org/rfc/rfc9651#section-4.2.3),
  [RFC 9651 section 3.3.3](https://www.rfc-editor.org/rfc/rfc9651#section-3.3.3)
- The key has 1 to 255 characters.
- A key belongs to the tenant, source and client of the caller and to the
  channel prefix. Two clients never share a key.

Rules:

- A missing key receives 400. (draft section 2.7)
- A field that is no valid Item, or an Item that is no String, receives
  400 as malformed. (draft section 2.1)
- An empty String, or one longer than 255 characters, is valid syntax but
  no acceptable key. It receives 400 as unacceptable.
- The fingerprint covers the resource type, the key of the route and the
  body. A key reused with another fingerprint receives 422. (draft sections
  2.4 and 2.7)
- A retry while the first request still runs receives 409. (draft sections
  2.6 and 2.7)
- A retry after the first request answered receives the stored answer:
  the same status, body and `ETag`. (draft section 2.6)
- The channel authorizes the caller again before it replays. A caller that
  lost the grant to create receives 404.
- An answer of 408, 409, 412, 429 or any 5xx status is not stored. The
  key is released, and a retry runs the request again. The same applies
  when the request fails with an unexpected error.
- Once the creation committed, the key is never released. When the
  answer of a committed creation fails, a retry receives 201 with the
  location of the record and without a body.
- A 412 did not perform the method, so it has no result to replay. A
  retry with the same key and body may send other conditions and is evaluated
  against the current record.
  [RFC 9110 section 13.1.1](https://www.rfc-editor.org/rfc/rfc9110#section-13.1.1)

Expiry (draft section 2.3):

- A key expires `IdempotencyRetention` after its first use. The default is
  24 hours.
- An expired key counts as unseen. A client must not retry after this time.
- A request whose host process ended before it answered keeps its key until
  the key expires. Until then a retry receives 409.

Stored answers carry the record, so the channel protects them with ASP.NET
Core data protection.

Problem types (RFC 9457 sections 3.1.3 and 4):

The draft defines no problem type; its examples use one illustrative URL. Each
idempotency problem therefore has a type URI of its own, so that its title stays
the same for every occurrence. Each type URI resolves to the section below that
explains how to resolve the problem. The body of every idempotency problem
therefore carries a link to its documentation. Other problems use `about:blank`.
[RFC 9457 section 4](https://www.rfc-editor.org/rfc/rfc9457#section-4), [draft
section
2.7](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#section-2.7)

| Status | Type | Title |
|---|---|---|
| 400 | `https://github.com/doka-labs/Doka.Scim/blob/main/docs/guides/rest-channel.md#idempotency-key-missing` | Idempotency-Key is missing |
| 400 | `https://github.com/doka-labs/Doka.Scim/blob/main/docs/guides/rest-channel.md#idempotency-key-malformed` | Idempotency-Key is malformed |
| 400 | `https://github.com/doka-labs/Doka.Scim/blob/main/docs/guides/rest-channel.md#idempotency-key-unacceptable` | Idempotency-Key is unacceptable |
| 422 | `https://github.com/doka-labs/Doka.Scim/blob/main/docs/guides/rest-channel.md#idempotency-key-reused` | Idempotency-Key is already used |
| 409 | `https://github.com/doka-labs/Doka.Scim/blob/main/docs/guides/rest-channel.md#idempotency-key-outstanding` | A request is outstanding for this Idempotency-Key |

### Idempotency-Key missing

The POST carried no `Idempotency-Key` header field. Generate a new random
key, such as a UUID, send it as a structured field String, for example
`Idempotency-Key: "8e03978e-40d5-43e8-bc93-6894a57f9324"`, and send the
request again. Reuse that key only for retries of the same request.

### Idempotency-Key malformed

The field is no valid structured field Item, or its Item is no String.
Send exactly one field line whose value is a quoted String, such as
`"8e03978e-40d5"`. Escape only `"` and `\` inside it, and use printable
ASCII characters only.

### Idempotency-Key unacceptable

The key is empty or longer than 255 characters. Send a key of 1 to 255
characters, such as a UUID.

### Idempotency-Key reused

The key was used before for another request: another record key or
another body. Send the new request with a new key. A retry of the first
request must repeat its record key and body exactly.

### Idempotency-Key outstanding

The first request with this key is still running. Wait and retry with the
same key and body; the retry then receives the answer of the first
request. If the first request never answers, the key stays held until it
expires.
