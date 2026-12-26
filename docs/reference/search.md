# Search

This reference describes the parameters, filters, authorization and cursors of a
SCIM search. [Search and pagination](../architecture/search-and-pagination.md)
explains the path of a request with diagrams, and [Authorize
searches](../guides/search-access.md) shows how a host supplies a grant.

## Page size and pagination method

`ScimSearchOptions` defaults to live keyset pagination, with cursor and offset
available, a 100-resource default (`DefaultPageSize`) and a 1000-resource
maximum (`MaximumPageSize`).

An administrator bounds every page of a client grant with `MaximumPageSize`. A
first page that names the `cursor` parameter with a larger `count` receives
`400 invalidCount`. An offset request and a request without a pagination
parameter are capped. This also applies when the default method serves them by
cursor, because RFC 9865 takes effect through the `cursor` parameter. A
continuation repeats the `count` of its first page.

`CursorLifetime` bounds how long each cursor stays valid. There is no separate
ceiling on the number of open cursors.

An unset `ScimSearchOptions.DefaultMethod` uses whichever pagination method the
service capabilities enable. A default set on purpose must name an enabled
method. The service capabilities may disable it, or it may name cursor
pagination while the cursor services are missing. The startup inspection then
reports the resource type as a missing prerequisite. Its searches answer HTTP
503 until the default or the capabilities are corrected.

A request that names both `cursor` and `startIndex` returns HTTP 400 by default.
`ScimSearchOptions.MixedMethodPreference` selects the method that wins instead.
It applies to every GET and POST search of the client binding whose grant
carries it, never to other bindings. The ignored parameter has no effect, but a
cursor stays bound to the whole request it was issued for. A continuation
therefore repeats both parameters.

`AllowPreviousCursor` controls reverse navigation, `AllowFilter` and `AllowSort`
control explicit use of the corresponding parameters. Discovery for an
authenticated binding combines those settings with service-level capabilities.
Optional discovery details explicitly omitted by the host stay absent. For
anonymous discovery the host publishes its public configuration.

A separate `MaximumMatchingResources` ceiling rejects genuinely oversized
authorized result sets with `400 tooMany`, before page size or seek can conceal
their size. Without a value every authorized result size is accepted.

## Repeated and overridden parameters

A single-valued search parameter that occurs more than once in the URL returns
HTTP 400 without `scimType`. A client binding can set
`ScimSearchOptions.AllowIdenticalDuplicates` to accept repetitions that carry
the same value after one URL decoding, so `count=1&count=%31` counts as one
`count=1`. Values are compared as text before any number or case handling:
`count=1&count=01` and `startIndex=0&startIndex=-1` stay rejected, and the
accepted value still has to pass every normal check. A cursor is bound to the
repeated form it was issued for.

A client binding can use `ScimSearchOptions.BodyPrecedenceFields` to let a POST
search body override specific URL fields. By default a double specification
returns HTTP 400. Even with this option, duplicate projection lists must name
the same set of paths with matching spelling.

This preserves the URL's requested and excluded fields. A client continuing such
a search must repeat the overridden URL parameter as well as the body parameter.
Changing only the losing URL value invalidates the cursor.

Both exceptions are granted per client binding and never by anything the request
carries. Body precedence applies only to the fields the binding names; there is
no switch for all fields. Whenever a search actually uses one of the exceptions,
the provider logs information event 4017. The event carries the policy revision
of the grant and the names of the affected fields, never their values.

A client that follows a search cursor preserves the spelling and values of any
custom URL parameters. For example, `x=a&X=b` and `x=a&x=b` identify different
queries.

## Filter evaluation

The EF store translates every search filter into the database query; it does not
load candidates to filter them in memory. `ScimFilterEvaluator` applies the same
rules to a single resource without EF Core or ASP.NET Core, for example in a
host's own component.

Both honor `caseExact` and compare `gt`, `ge`, `lt` and `le` by the attribute
type. All conditions inside a value path such as `emails[type eq "work" and
value co "home"]` must hold for the same list element. A comparison operator,
including `ne`, selects only resources that have a value for the attribute; to
include resources without one, use `not (displayName eq "x")` instead of
`displayName ne "x"`.

A comparison of a multi-valued complex attribute without a sub-attribute, such
as `emails co "example.com"`, compares its `value` sub-attribute. The example
filters in RFC 7644 Figure 2 do the same; a comparison of a singular complex
attribute such as `name eq "x"` is rejected with `invalidFilter`. [RFC 7644
section 3.4.2.2](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.4.2.2)

### Filter limits

`ScimSearchOptions.FilterLimits` sets three independent limits per complete GET
or POST filter. The defaults are 32 simultaneously open groups or value paths,
100 atomic conditions and 65,536 decoded UTF-8 bytes. Repeated conditions count
separately.

A value path shares the enclosing filter's condition budget. A budget rejection
returns HTTP 400 and identifies the effective limit in `detail`, omitting the
submitted expression and `scimType`. A filter within the target limit can still
exceed its own decoded byte limit and receive HTTP 400.

A cursor is bound to the limits it was issued under. After a change of
`FilterLimits`, in either direction, a continuation returns HTTP 400 and no
resources. A filter above the new limits is reported as such, every other
filter as `invalidCursor`. The client starts the search again.

### Personal data in a URL

A filter on personal data of a User is accepted only in the body of a POST
search, not in a URL. This covers the values of `emails`, `phoneNumbers` and
`ims`, and the sub-attributes of `name` and `addresses` other than `type` and
`primary`. It also covers a `userName` that contains `@`. A GET with such a
filter returns HTTP 403 with `scimType` `sensitive`; see
[D-061](../decisions/D-061-refuse-personal-data-in-get-filters.md).

A channel with the Entra or Okta compatibility profile may compare `userName`
and the value of `emails` with `eq` in a GET filter. Both clients look up a user
that way before they create it. The address is then part of the URL, so the host
removes or protects the query string in its request logs, traces and proxies.
All other personal data stays refused in a URL there as well.

An extension attribute is not known to hold personal data. A host that stores an
address there lets `ScimSearchGrant.RestrictsUriFilter` return true for it. The
same rule then applies. [RFC 7643 section
4.1.2](https://www.rfc-editor.org/rfc/rfc7643.html#section-4.1.2), [RFC 7643
section 3.3](https://www.rfc-editor.org/rfc/rfc7643.html#section-3.3)

## Request target and /.search

After resolving access, GET and POST search check the raw request target before
reading the filter or search body. The limit is the host request target limit,
`ScimRequestTargetOptions.MaximumBytes` (8,000 bytes by default).
`ScimSearchGrant.MaximumRequestTargetBytes` can only lower it for one binding; a
larger value has no effect. A target over the limit receives HTTP 414.

POST /.search carries long filters in the body without enlarging the URL.

`/.search` below the base path or a collection accepts POST and OPTIONS. Every
other method receives HTTP 405 with `Allow: POST, OPTIONS`. This holds in any
letter case of the segment. For that reason `.search` is not an admissible
resource identifier. An identifier generator that returns it, in any letter
case, fails the creation with HTTP 500.

## Authorized inventory

A `ScimSearchGrant` binds a tenant, source and actor to the authorized object
inventory returned by the host. An empty ID set denies all objects. A null set
grants the whole inventory within that tenant and source. Schema and field
permissions still apply.

A `ScimProvisioningAccess` without a search grant searches the whole inventory
of its tenant and source with the default search options. Search authorization
by the channel and the provisioning resolver, field read grants and the search
rate limit apply unchanged.

Such an access derives its authorization revision from the read rights of the
caller. A change of these rights ends running cursors with `invalidCursor`
([D-042](../decisions/D-042-search-the-whole-inventory-when-the-host-passes-no-search-grant.md)).
A host whose search policy changes in another way passes an explicit grant with
its own revision. A cursor issued without
a grant ends with `invalidCursor` once the host supplies a grant, unless that
grant allows continuation from the prior revision.

A read policy on the provisioning scope limits every search. When it withholds
the enterprise extension, a broader grant on an individual search still excludes
it. Filtering on its employee number returns 403, including on a count-only
search. A count-only search on an allowed login can still return the matching
total.

## Changed rights during a search

Search resolves the host grant again before releasing a page, including a
count-only response. The resolver must observe revocations on repeated calls
within one HTTP request.

The admitted grant can disappear or change its revision during the database
query. The first page then returns 503, and a cursor continuation returns 400
with `invalidCursor`. Both omit the result list, total and cursor. A client can
retry the search under its current grants.

The default invalidates affected cursors. `CanContinuePriorRevision` allows the
host to prove an approved pure rights expansion against a specific prior
revision. `RetainAfterAuthorizationChange` explicitly allows the broader
alternative that also retains positions after a restriction.

Every page still uses the current rights and count. The explicit administrative
invalidation hook overrides both modes. Every serving instance needs the shared
Data Protection key ring until the cursors expire. Reference-only mode uses the
same protected continuation and expiry contract.

The shared cursor store observes policy changes seen during search and persists
random epochs for the actor and each search audience. An epoch marks one state
of the authorization, and a cursor belongs to one epoch. Returning to an old
observed policy does not restore expired permissions or resurrect previously
invalidated cursors.

## Root search

For each readable type in a root search, resolve the same tenant, source, actor,
service base and Entra connection. Two active Entra connections in one source
still identify separate bindings. Conflicting bindings yield a SCIM 503 error.

If the binding changes before response release, a search withholds the page and
a direct resource read conceals the object.

For a root search, all participating grants bound the raw request target and
encoded continuation size. The smallest applicable limit wins. A new cursor
expires at the shortest applicable lifetime and uses a durable reference if any
participating grant requires one. These rules also apply when the current page
contains resources of just one type.

When computing authenticated search capabilities, discovery checks activation of
an Entra connection only for a matching tenant, source and service base. The
connection also needs a visible resource schema and a usable search grant. An
inactive binding for such a grant yields a SCIM error with status 503. A group
grant without permission to read its resource identity also leaves a root search
over authorized users available.

## Consistency views

`IScimSearchConsistency` selects an explicitly qualified host view by stable
contract ID. The live default issues ordinary relational seeks.

For snapshot semantics the host must retain membership and corresponding
resource values and revisions until expiry. It must also recheck current rights
on each page and document deletion and cleanup behavior. The position's
`ViewState` is carried inside the protected cursor. Changing the view contract
invalidates the continuation.

A view returns each resource ID at most once within a page, including root
search across resource types. A repeated ID makes the page inconsistent. The
HTTP endpoint returns 503 before publishing that page or its cursors. Identity
comparison is case-sensitive. [SCIM resource
identity](https://www.rfc-editor.org/rfc/rfc7643.html#section-3.1)

## Search rate

Every search consumes permits of the host's search rate policy; see [Limit the
rate of SCIM searches](../guides/search-rate.md).
