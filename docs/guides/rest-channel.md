# Serve customer records through the REST channel

The REST channel serves the users and groups of a tenant in the customer's own
record format. Every request runs through the same SCIM operations, configured
channel, optional access resolver and field rules as SCIM over HTTP. The request
resolves its channel the same way: the channel whose caller match fits the
caller decides which operations and fields it may use. That channel must be
declared with `ScimChannelKind.Rest`. A REST request whose caller maps to a SCIM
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
- OPTIONS answers 204 with `Allow`, which lists the methods the caller may apply
  to the record. For an existing record this is each of GET, HEAD, PUT, PATCH
  and DELETE whose grant the caller holds. For a key of no record these are PUT
  and POST when the caller may create. The answer carries
  `Accept-Patch: application/merge-patch+json` only when it lists PATCH. A
  caller who cannot resolve the key receives the answer GET would give, such as
  404. [RFC 5789 section
       3.1](https://www.rfc-editor.org/rfc/rfc5789#section-3.1)
- CONNECT and TRACE receive 405 with the same `Allow` list.
- Any other method receives 501 without `Allow`. Method names are
  case-sensitive, so `delete` is an unknown method and deletes nothing. The
  same applies to the list routes.
  [RFC 9110 section 9.1](https://www.rfc-editor.org/rfc/rfc9110#section-9.1)
- A request without authentication receives 401. The `WWW-Authenticate`
  challenge comes from the host's authentication scheme.

The channel sends no CORS header fields. A host that serves browsers of another
origin adds the CORS middleware of ASP.NET Core. The middleware then answers the
preflight requests.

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

The write resolves the key once more inside its transaction. It takes effect
only when the key still selects the same resource there. The same applies to
the keys of the members that a Group record sets.

| State of the key inside the transaction | Answer |
| --- | --- |
| It selects another resource or none | 409 with the code [`concurrent-change`](#concurrent-change), or 412 when the request has `If-Match` |
| It selects several resources | 409 with the code [`ambiguous-key`](#ambiguous-key) |
| A creation finds a resource with the key | PUT replaces that record, after its conditions are evaluated against it. `If-None-Match: *` therefore receives 412. POST receives 409 with `scimType` `uniqueness`. |

None of these answers names the other resource, and nothing is written. Send the
request again to resolve the key anew.

Two creations of the same key that run at the same time through REST or file
channels never store two records. This also holds when a SCIM client stores the
key before the creation. A SCIM client itself may store an `externalId` that
another resource already has. The key then selects several resources, and the
channel writes none of them.

The check is part of the EF Core store that `AddScimResourceStore<TContext>()`
registers. An own implementation of `IScimResourceService` does not receive the
key of a write, so do not run a REST or file channel on one.

A write that would change a field whose value a channel of a higher rank wrote
receives 409, and the record keeps the value. Over SCIM the same refusal
receives 403
([D-055](../decisions/D-055-resolve-concurrent-writers-by-a-configured-rank-per-field.md)).

A key field in the body must name the key of the route. Otherwise the
request receives 422 with the code [`invalid-row`](#invalid-row).

Group members are listed by the keys of their users. Each member key
resolves through the key of the user collection. A key that matches no user
receives 422 with the code [`missing-member`](#missing-member). Members the
format cannot name, such as nested groups, are kept when a request changes the
member keys, even when the channel cannot read them. A record omits the member
list when the channel may not read it.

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
  ([D-054](../decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md)).
  An attribute the channel can read but not write keeps its value when the body
  lacks it. A different value receives 403. An attribute the channel cannot see
  is ignored and keeps its value.
- Without conditions the SCIM PUT is bound to the version of the stored resource
  it carries over. A change in between receives 409.

PATCH applies a JSON merge patch to the record.
[RFC 7396](https://www.rfc-editor.org/rfc/rfc7396)

- A member with `null` removes the field.
- An object merges into the field it names.
- Any other value, including an array, replaces the field as a whole.
- A field, list element type or member list that the channel may neither read
  nor write receives 422, the same as an unmapped member. Nothing is changed,
  because a patch applies as a whole or not at all. `null` for it changes
  nothing. [RFC 5789 section
  2](https://www.rfc-editor.org/rfc/rfc5789#section-2)
- The key field may repeat the addressed key even when the channel cannot see
  its attribute.
- A field the channel may write but not read is changed. The answer does not
  show it.
- A member or list position the record format does not map receives 422,
  because the record cannot hold its value; `null` for it changes nothing.

- A value that is no object, or an object in place of a list, where the
  record format keeps fields below it receives 422. The same holds for a PUT
  or POST body.
- `null` for the key field would leave the record without its key. It receives
  422 with the code [`missing-key`](#missing-key).
- A patch that is valid JSON but no object would replace the whole record
  with a value that is no record. It receives 422.
  [RFC 7396 section 2](https://www.rfc-editor.org/rfc/rfc7396#section-2),
  [RFC 5789 section 2.2](https://www.rfc-editor.org/rfc/rfc5789#section-2.2)

For example, a channel can neither read nor write `department`. This patch
assigns a value to it:

```json
{ "display": "Changed", "department": "Ops" }
```

The answer is 422, and `display` keeps its stored value too:

```json
{
  "type": "https://github.com/doka-labs/Doka.Scim/blob/main/docs/guides/rest-channel.md#invalid-row",
  "title": "The record is invalid",
  "status": 422,
  "detail": "The body carries a value the record has no field for.",
  "code": "invalid-row",
  "scimType": "invalidValue"
}
```

This patch carries `null` for it:

```json
{ "display": "Changed", "department": null }
```

The answer is 200. `display` changes, and the stored `department` stays.

A record format may map the `value` of a reference without its `$ref`, such as
only the id of a manager. When PUT or PATCH changes or removes that `value`, the
stored `$ref` is removed with it. The channel needs the right to write the
`$ref`; without it the request is refused and changes nothing. An unchanged
`value` keeps its `$ref`.

A body the channel cannot read and a record it cannot store differ:

- A body that is no well-formed UTF-8 receives 400; a leading byte order
  mark is ignored.
  [RFC 8259 section 8.1](https://www.rfc-editor.org/rfc/rfc8259#section-8.1)
- A body that is no JSON receives 400. A PUT or POST body must be one
  JSON object; any other body receives 400. The code is
  [`malformed-body`](#malformed-body).
- A well-formed body whose record breaks the format or the SCIM schema receives
  422. [RFC 9110 section
  15.5.21](https://www.rfc-editor.org/rfc/rfc9110#section-15.5.21)

## Convert field values

A record returns each mapped field with the stored SCIM value. A field with
a conversion in `ScimImportField` returns a value only when the field also
names `convertBack`. That function converts the stored SCIM value back to
the customer value for GET, the list and the answers of PUT, PATCH and
POST. Without `convertBack` the field is absent from returned records, but
a write still sets it. A `convertBack` that returns JSON null leaves the
field out. One that fails answers 500 without its error detail.

## Read problem details

Errors are problem details with the media type `application/problem+json`. This
includes a refused connection without TLS, refused credentials and an unexpected
failure. The host's own authentication scheme can write its own answer to 401.
[RFC 9457](https://www.rfc-editor.org/rfc/rfc9457)

A problem carries the members `type`, `title`, `status` and `detail`. A problem
that says more than its status also carries `code`, a stable value for programs.
Read `code` instead of `title` or `detail`.

```json
{
  "type": "https://github.com/doka-labs/Doka.Scim/blob/main/docs/guides/rest-channel.md#missing-member",
  "title": "A member does not exist",
  "status": 422,
  "detail": "A member key matches no user.",
  "code": "missing-member",
  "scimType": "invalidValue"
}
```

- `type` is the base URL of the channel followed by the code. By default it
  opens the section of the code below. `ProblemTypeBase` in
  `ScimRestChannelOptions` replaces the base URL, for example with the
  documentation of the host. The code follows the base URL directly, so the
  value ends with `/` or `#`.
- `title` is the same for every occurrence of a type.
  [RFC 9457 section 3.1.3](https://www.rfc-editor.org/rfc/rfc9457#section-3.1.3)
- `scimType` carries the SCIM error keyword when the SCIM operation named one.
  [RFC 7644 section 3.12](https://www.rfc-editor.org/rfc/rfc7644#section-3.12)
- A problem that says no more than its status has the type `about:blank`, the
  reason phrase of the status as title, and no `code`. Examples are 403, 404,
  412 and 415.
  [RFC 9457 section 4.2.1](https://www.rfc-editor.org/rfc/rfc9457#section-4.2.1)

The class `ScimRestProblemCodes` lists the codes:

| Status | Code | Title |
|---|---|---|
| 422 | [`invalid-row`](#invalid-row) | The record is invalid |
| 422 | [`missing-key`](#missing-key) | The record has no key |
| 422 | [`missing-member`](#missing-member) | A member does not exist |
| 400 | [`malformed-body`](#malformed-body) | The body is malformed |
| 409 | [`ambiguous-key`](#ambiguous-key) | The key is ambiguous |
| 409 | [`concurrent-change`](#concurrent-change) | The record changed concurrently |
| 409 | [`outranked`](#outranked) | A higher rank holds the field |
| 409 | [`uniqueness`](#uniqueness) | The value is already in use |
| 400 | [`invalid-filter`](#invalid-filter) | The filter is invalid |
| 400 | [`too-many`](#too-many) | The request matches too much |
| 400 | [`mutability`](#mutability) | The field cannot be changed |
| 400 | [`invalid-syntax`](#invalid-syntax) | The structure is invalid |
| 400 | [`invalid-path`](#invalid-path) | The path is invalid |
| 400 | [`no-target`](#no-target) | The path selects nothing |
| 400 | [`invalid-value`](#invalid-value) | The value is invalid |
| 403 | [`sensitive`](#sensitive) | The URI carries sensitive data |
| 400 | [`invalid-cursor`](#invalid-cursor) | The cursor is invalid |
| 400 | [`expired-cursor`](#expired-cursor) | The cursor has expired |
| 400 | [`invalid-count`](#invalid-count) | The count is invalid |
| any | [`scim-error`](#scim-error) | The SCIM operation failed |

The five codes of idempotency keys are listed under [Send idempotency
keys](#send-idempotency-keys).

When SCIM refuses the content of a record with 400, the channel answers 422 with
`invalid-row`. The SCIM error keyword, such as `mutability` or `invalidPath`, is
then in `scimType`.

### Invalid row

The body is well-formed, but the channel cannot store it as a record. A field is
unknown to the format, a value has the wrong type, or a required field is
missing. The same answer comes when an object names a member twice or the key
field names another key than the route. Read `detail`, correct the record and
send it with a new idempotency key.

### Missing key

The patch removes the key field. A record cannot lose its key. Leave the key
field out of the patch, or repeat the key of the route.

### Missing member

A member key of the group matches no user the channel can search. Create the user
first, or remove the key from the list. The request may then be sent again with
the same idempotency key.

### Malformed body

The body is no well-formed UTF-8, no JSON, or no JSON object where a record is
required. Correct the serializer of the client.

### Ambiguous key

Several resources carry the key, and the channel never guesses. Remove the key
from all but one resource through SCIM.

### Concurrent change

Another writer changed the record while the request ran. Nothing was written.
Send the request again; the same idempotency key is allowed.

### Outranked

A channel of a higher rank wrote one of the fields, so this channel may not
change it. Leave the field out, or change it in the source that owns it.

### Uniqueness

Another record already holds the key or a value that must be unique, such as the
user name. Update the existing record with PUT or PATCH, or send another value.

### Invalid filter

The list query cannot be evaluated as a filter. Compare only mapped fields that
hold single values.

### Too many

The request matches more records than the host allows. Narrow the query.

### Mutability

The request changes a field that cannot be changed after the record exists.
Leave the field at its stored value.

### Invalid syntax

The request does not have the structure the SCIM operation needs. Read `detail`
and correct the request.

### Invalid path

A field of the request leads to no attribute of the resource. This points to the
record format of the host. Report it to the operator of the host.

### No target

A change selects a list element that does not exist. Read the record again and
send the change for its current state.

### Invalid value

A parameter of the list has a value its field cannot hold. Correct the
parameter.

### Sensitive

The request URI carries data that must not appear in a URI. Send the query
without that data.

### Invalid cursor

The cursor belongs to another query, or it is no cursor of this list. Repeat
every parameter of the first page, or start again without a cursor.

### Expired cursor

The cursor is too old. Start again without a cursor.

### Invalid count

The value of `count` is no number the list accepts. Send a positive number.

### SCIM error

The host raised an error keyword of its own. It travels in `scimType`. Ask the
operator of the host for its meaning.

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

The conditions are evaluated before the body is processed. The key resolution,
the authorization and the checks of the media type, the content coding and the
declared length come first. A 415 or 413 therefore wins over a failed condition.
A key field, a member key or a body shape is checked only after the conditions
held. [RFC 9110 section
13.2.1](https://www.rfc-editor.org/rfc/rfc9110#section-13.2.1)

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

An idempotency key lets a client repeat a write whose answer it never received.
POST requires the `Idempotency-Key` header field. PUT, PATCH and DELETE accept
it; without it they run each time. The channel follows the Internet-Draft
draft-ietf-httpapi-idempotency-key-header-09. The draft is not an RFC. [draft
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

- A POST without a key receives 400. (draft section 2.7)
- A field that is no valid Item, or an Item that is no String, receives
  400 as malformed. (draft section 2.1)
- An empty String, or one longer than 255 characters, is valid syntax but
  no acceptable key. It receives 400 as unacceptable.
- The fingerprint covers the method, the resource type, the key of the route and the body.
  A key reused with another fingerprint receives 422. (draft sections 2.4 and
  2.7)
- A retry while the first request has no recorded answer receives 409. (draft
  sections 2.6 and 2.7)
- The channel authorizes the caller again before it replays. A caller that
  lost the grant receives 403 or 404.

Answer of a retry after the first request finished (draft section 2.6):

- A successful write returns its first status with the record as it is now. A
  later change of the record is kept, and the answer shows it.
- When the record no longer exists, or the caller may no longer read it, the
  retry receives the first status without a body. It never creates the record
  again. A retried DELETE receives 204.
- A refused write that returned 400 or 422 returns the same status, `type` and
  `code`. Its `detail` only says that the first request was refused.

Requests that run again:

- 422 with `missing-member` and any 401, 403, 404, 408, 409, 412, 413, 415, 428,
  429 or 5xx release the key. Their cause can end, so a retry runs the request
  again. The same applies when the request fails with an unexpected error.
- A 412 did not perform the method, so it has no result to replay. A
  retry with the same key and body may send other conditions and is evaluated
  against the current record.
  [RFC 9110 section 13.1.1](https://www.rfc-editor.org/rfc/rfc9110#section-13.1.1)
- Once the write committed, the key is never released. This also holds when the
  client disconnects or the answer fails after the commit.

Expiry (draft section 2.3):

- A key expires `IdempotencyRetention` after its first use. The default is
  24 hours.
- An expired key counts as unseen. A client must not retry after this time.
- A request whose host process ended before it answered keeps its key until
  the key expires. Until then a retry receives 409.
- When the store does not confirm the receipt of a finished request, the client
  still receives the true answer. The host logs event 4032. When the store
  cannot release a key, the host logs event 4033. In both cases the key can stay
  held until it expires.
- A request that runs longer than its key is valid loses the reservation, and
  another request can reserve the same key. Each reservation has its own
  identifier. The late request keeps its own answer and changes neither the
  reservation nor the receipt of the other one. The host logs event 4034 when
  such a request ends. The event does not report the expiry of a key: a key can
  expire without it.
- The events 4032 and 4033 name the type of the failure and the correlation ID of
  the request. They contain no message of the store.

An idempotency key does not promise that a write runs exactly once. After a 409
with `idempotency-key-outstanding`, a client must not repeat the write with a
new key on its own, because the first write may be stored and the record may have
changed since. [REST request has no
receipt](../runbooks/deployment-and-recovery.md#rest-request-has-no-receipt)
describes the steps.

Stored data:

- The store keeps a receipt per key: the status, the id of the resource and the
  problem code. It keeps no record, no field value and no text of the answer.
- The idempotency key and the fingerprint are stored as SHA-256 hashes.
- Each new key removes up to 100 expired ones, so expired receipts do not pile
  up and no request pays for all of them.

Problem codes:

The draft defines no problem type; its examples use one illustrative URL. Each
problem has a type of its own that opens the section below it.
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

The key was used before for another request: another method, another record key
or another body. Send the new request with a new key. A retry of the first
request must repeat its method, record key and body exactly.

### Idempotency-Key outstanding

The first request with this key has no recorded answer. It still runs, or it
ended and its answer could not be recorded. The answer does not tell which, nor
whether the first write is stored.

Wait and retry with the same key and body. When the first request finishes, the
retry receives its status. When the 409 persists, stop retrying. Do not send the
write again after the key expired or with a new key, because it could undo a
later change of the record. The same applies to a DELETE: the key may address
another record by then. The operator follows [REST request has no
receipt](../runbooks/deployment-and-recovery.md#rest-request-has-no-receipt).
