# Request limits

This reference lists the limits a request passes: the server's own limits, the
byte and structure limits of the provider, and the time budgets.
[Configuration](configuration.md) lists the option types with their ranges.

## Request target

`MapScimProvider` checks the original escaped request target from the server's
`IHttpRequestFeature.RawTarget` before running the selected SCIM endpoint.
`ScimRequestTargetOptions.MaximumBytes` defaults to 8000, including the path,
query separator and query. A target in absolute form, such as
`http://scim.example/scim/v2/Users`, counts with its scheme and authority. A
provider-controlled rejection returns HTTP 414 with
`Cache-Control: no-store`.

Individually mapped endpoints apply the limit when
`WithScimRequestTargetLimit()` is attached to their common route group. Upstream
rewriting or buffering determines what actually reaches Kestrel. [ASP.NET Core
request
features](https://learn.microsoft.com/en-us/dotnet/api/microsoft.aspnetcore.http.features.ihttprequestfeature.rawtarget?view=aspnetcore-10.0)

## Kestrel limits

With `builder.WebHost.UseScimKestrelHosting()`, the host resolves
`ScimKestrelLimits`, which reports its effective request-line, header and
minimum-rate settings. Kestrel 10 defaults to 32768 total header bytes, 100
header fields and 30 seconds for header reception. [Set the data
rates](#set-the-data-rates) gives the minimum rates.

These native limits apply to the listener and therefore cover other applications
on the same listener. They may reject an incoming request before application
code can format a SCIM error.

`MaxRequestLineSize` also counts HTTP/1 request-line overhead or the required
HTTP/2 and HTTP/3 pseudoheaders. Native overrides are set in code, with
`ConfigureKestrel` or the callback to `UseScimKestrelHosting`; the `Kestrel`
configuration section configures endpoints and certificates, not these limits.

Debugger attachment, HTTP multiplexing, transport buffering, and upstream
gateways affect observed timing. [Microsoft Kestrel
options](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/servers/kestrel/options?view=aspnetcore-10.0)

### Header size

Kestrel applies `MaxRequestHeadersTotalSize` itself while it parses the header
section, before any SCIM code runs. The provider adds no second header counter.
Kestrel 10 counts as follows:

- HTTP/1.1 counts every header line including its CRLF, but not the empty line
  that ends the section. Repeated fields count line by line. A request over the
  budget receives HTTP 431 with an empty body.
- Chunked trailers continue the same budget, and the empty line that ends the
  header section counts against it. Trailers over the budget also receive HTTP
  431; the provider has read the body but has not processed it.
- HTTP/2 counts the decoded name and value bytes of every field, including the
  pseudo-header fields. It omits the 32-byte per-field overhead of
  `SETTINGS_MAX_HEADER_LIST_SIZE`, which Kestrel advertises with the same
  number. HPACK compression does not shorten the budget: a field repeated from
  the dynamic table counts at its full decoded size.
- An HTTP/2 header block above the budget receives HTTP 431 on its stream. Above
  twice the budget, Kestrel closes the connection with `PROTOCOL_ERROR`. HTTP/2
  request trailers are only checked against twice the budget and close the
  connection when they exceed it.
- HTTP/3 is not enabled by default and is not qualified for this provider. A
  host that enables it has to verify the counting itself.

The budget limits accepted bytes, not memory. Decoding can hold up to twice the
budget per HTTP/2 header block, plus the HPACK table
(`Http2Limits.HeaderTableSize`, 4096 bytes by default). Each field name and
value is also limited by `Http2Limits.MaxRequestHeaderFieldSize`, which defaults
to 32 KiB.

The limit is server-wide and also applies to other applications on the same
listener. Upstream proxies apply their own limits. [Kestrel request
limits](https://learn.microsoft.com/en-us/dotnet/api/microsoft.aspnetcore.server.kestrel.core.kestrelserverlimits.maxrequestheaderstotalsize?view=aspnetcore-10.0)

### Header count

Kestrel also applies `MaxRequestHeaderCount`, which defaults to 100, while it
parses the header section. Kestrel 10 counts each received field:

- HTTP/1.1 counts each header line. A repeated name or a second `Cookie` line
  counts again, while one line with comma-separated values counts once. A
  request over the limit receives HTTP 431 with an empty body.
- HTTP/2 counts the pseudo-header fields, each cookie crumb, and each field
  repeated from the HPACK table. A request over the limit receives HTTP 431 on
  its stream. Above twice the limit, Kestrel closes the connection with
  `PROTOCOL_ERROR`.
- Trailers continue the same count. On HTTP/1.1 trailers over the limit receive
  HTTP 431. On HTTP/2 they close the connection above twice the limit. HTTP/2
  trailers that arrive before the stream starts processing are included in the
  request's own check and can turn the response into HTTP 431.

In each case the request either completes or has no effect. The provider counts
no header fields itself.

### Header reception time

`RequestHeadersTimeout`, 30 seconds by default, bounds how long Kestrel waits
for the header section. Kestrel 10 applies it as follows:

- HTTP/1.1 starts the deadline with the first byte of a request and ends it when
  the header section is complete. Idle time before a request, including between
  keep-alive requests, falls under `KeepAliveTimeout`. A request whose headers
  do not arrive in time receives HTTP 408 with an empty body and is not
  processed. Earlier requests on the same connection keep their results.
- HTTP/2 applies the deadline only while a header block waits for its
  continuation frames. When it expires, Kestrel aborts the connection instead of
  answering 408. The client may receive `GOAWAY` with `INTERNAL_ERROR` before
  the reset, or only the reset.
- The deadline does not continue after the headers. The request body, trailers,
  database work and the response fall under their own limits, such as
  `MinRequestBodyDataRate`, `ScimRequestBodyOptions.MaximumReceptionTime` and
  `ScimOperationBudgetOptions`.
- Kestrel checks deadlines once per second, so a request is cut off after the
  configured time, not exactly at it. Kestrel does not enforce these deadlines
  while a debugger is attached.

The deadline applies to every endpoint on the listener. Kestrel takes it from
the options set in code. Neither the `Kestrel` configuration section nor its
reload changes it. Restart the host to apply a new value. The provider starts no
header timer of its own.

### Set the data rates

`MinRequestBodyDataRate` and `MinResponseDataRate` take a `MinDataRate` with a
rate and a grace period. Both default to 240 bytes per second and 5 seconds.
Kestrel accepts any rate above zero and a grace period of more than one second.
Null switches a rate off, and `UseScimKestrelHosting` keeps it switched off.

```csharp
builder.WebHost.UseScimKestrelHosting(limits =>
{
    limits.MinRequestBodyDataRate = new MinDataRate(1000, TimeSpan.FromSeconds(10));
    limits.MinResponseDataRate = new MinDataRate(1000, TimeSpan.FromSeconds(10));
});
```

A host can also change a rate for one HTTP/1.1 request through
`IHttpMinRequestBodyDataRateFeature` and `IHttpMinResponseDataRateFeature`. On
HTTP/2 the response feature is missing. The request feature there only accepts
null, which switches the rate off for that request; reading it or setting
another value throws `NotSupportedException`. [Minimum data
rates](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/servers/kestrel/options?view=aspnetcore-10.0)

Kestrel checks both rates once per second. It ignores extra time when a check
comes late, and it does not enforce the rates while a debugger is attached.

### Body data rate

A request body that arrives slower than Kestrel's `MinRequestBodyDataRate` is
cut off before the provider acts on it. HTTP/1.1 answers 408 with a SCIM error
body.

Kestrel 10 measures the rate as follows:

- It counts the body bytes the application reads, before content decoding. On
  HTTP/1.1 the framing of chunks does not count.
- The time runs only while the application waits for body data. Pauses of the
  application between two reads do not count, apart from the rest of the current
  one-second step.
- The rate is the average since the start of the body: all counted bytes divided
  by all counted time. A fast start can therefore cover a slower part later.
- During the grace period nothing is cut off. After it, the average covers the
  whole time, including the grace period.
- The measurement ends when the body is complete.
- On HTTP/2 the check pauses while the flow control window of the connection is
  nearly used up, because the client may then not send.

On HTTP/2, ASP.NET Core 10.0.16 and later reset only the slow stream with
`RST_STREAM` and `INTERNAL_ERROR`; other streams on the same connection
continue. Earlier ASP.NET Core 10 versions enforced the rate per connection. A
slow stream could therefore hold the connection while faster streams kept it
above the rate.

The provider needs the 10.0.16 servicing release or later: ASP.NET Core 10.0.16
fixes CVE-2026-133296, and the .NET runtime 10.0.16 fixes CVE-2026-128145.
[CVE-2026-133296](https://github.com/dotnet/announcements/issues/540)

### Response data rate

Kestrel aborts the connection when a client takes a response too slowly. The
status line may already be sent, so the client sees a truncated response and no
SCIM error. A stored write stays stored; the client reads the resource or
repeats the request.

Kestrel 10 sets a deadline for the written bytes instead of an average:

- Each write that Kestrel flushes adds its size divided by the rate to the time
  allowed. The count covers all bytes written to the connection, including
  header fields and framing.
- A single write always gets at least the grace period, and up to one second
  more because of the check interval. The grace period does not add up over
  several writes.
- The abort needs a write that is still waiting for the client when the deadline
  passes. Bytes that fit into the buffers of the server and the operating system
  count as written.
- On HTTP/2 the rate applies to the whole connection. An abort ends every stream
  of the connection. A stream that waits for the flow control window of the
  client also counts as a waiting write.

A large response therefore gives a client that stopped reading a long time. At
the default rate, the provider's single write of a body gets as many seconds as
the body has bytes, divided by 240. For a body of 1 MB that is more than an
hour. Such a client occupies the connection and its buffers for that time. Set a
higher `MinResponseDataRate` when large pages are common.

## Body size

Request bodies outside Bulk are limited to 10,485,760 bytes by default; pass
`maxBodyBytes` to `MapScimProvider` to change the limit. It covers resource
creation, PUT, PATCH and POST search, including registered resource types.

Bulk has its own budget in `ScimBulkOptions.MaxPayloadBytes`, and the push and
poll routes of security events have theirs in
`ScimSetTransportOptions.MaximumBytes`. All three default to 10,485,760 bytes,
and none of them changes the others. A lower `maxBodyBytes` does not lower the
limit for Bulk or for security events. A body over the limit returns HTTP 413
with a SCIM error that names the limit and has no `scimType`.

The server's own request body limit applies before the provider reads a body,
and the provider never raises it. Kestrel, HTTP.sys and IIS default to
30,000,000 bytes, above both SCIM defaults.

`/ServiceProviderConfig` publishes as `bulk.maxPayloadSize` the smaller of the
Bulk budget and the server limit for `/Bulk`. That server limit is the
size-limit metadata on the Bulk route, such as `RequestSizeLimitAttribute`, when
present. Otherwise it is the server-wide limit the discovery request carries in
`IHttpMaxRequestBodySizeFeature`. Size-limit metadata on the discovery route
itself cannot be told apart from the server-wide limit.

IIS also applies `maxAllowedContentLength`, and a reverse proxy can apply its
own limit. The application sees neither, so keep them at or above the published
value.

A request above the server limit receives the server's HTTP 413 without a SCIM
error. A host that calls `UseScimKestrelHosting` compares the limits at startup.
It logs warning 4016 for each SCIM route that reads a body and whose Kestrel
limit, after size-limit metadata, is below the provider's limit. [ASP.NET Core
request body
size](https://learn.microsoft.com/en-us/dotnet/api/microsoft.aspnetcore.http.features.ihttpmaxrequestbodysizefeature?view=aspnetcore-10.0)

## Body reception time

`ScimRequestBodyOptions.MaximumReceptionTime` defaults to 300 seconds from the
first provider read through complete content decoding. Each content-coding stage
including the original transfer payload must fit its endpoint's byte limit.
Incomplete input can yield HTTP 408.

The provider decodes gzip, deflate and Brotli request bodies itself. Do not run
request decompression middleware on SCIM routes. It removes the content coding.
The provider would then apply its limit for encoded bytes to decoded ones.

Exhausting the processing window after complete reception yields HTTP 503.
Atomic mappings share their write's token and deadline. Admission remains
occupied while the provider awaits actual work and transaction cleanup.

## JSON depth

`ScimRequestBodyOptions.MaximumJsonDepth` defaults to 64 simultaneously open
objects and arrays across the decoded SCIM request. A registered
`ScimRequestBodyOptions` instance with a positive integer changes the limit. The
outer object counts as one.

Resource writes, PATCH, Bulk and POST search share this limit, including unknown
fields and nested operation envelopes. An application parsing search requests
through the protocol package can pass the same limit to
`ScimSearchRequest.ParseBody`. Exceeding the limit returns a SCIM HTTP 400
response without a `scimType`.

The provider checks the entire Bulk before its first mutation. Accepted
asynchronous operations retain the depth used at admission across host restarts.
Separate hosting, byte and operation-count limits still apply.

## PATCH operations

`ScimRequestBodyOptions.MaximumPatchOperations` defaults to 100 and accepts
positive integers. It applies to each PATCH, including each PATCH inside Bulk.
An accepted asynchronous operation retains its PATCH limit across host restarts.
A PATCH with more operations than `MaximumPatchOperations` returns HTTP 400
without a `scimType` before any change is made.

## Resolved references

References such as members, managers and applications have no limit of their own.
Three other limits bound them:

- The body size bounds the references one request can name.
- The operation count bounds the PATCH or Bulk operations that name them.
- The processing time ends a request whose references take too long to resolve;
  it then answers HTTP 503 and changes nothing.

## PATCH paths

`ScimRequestBodyOptions.PatchPathLimits` takes a `ScimFilterLimits` instance and
sets the depth, condition count or decoded UTF-8 byte limit of each complete
PATCH path. The defaults are 32 open groups or value paths, 100 atomic
conditions and 65,536 bytes.

Each path in an individual or Bulk PATCH receives its own budget. Bulk reference
resolution and the write service use the same limits. Deferred PATCH execution
retains the limits accepted for that request across restarts. The same immutable
instance can serve this property and `ScimSearchOptions.FilterLimits`.

## Processing time

`ScimOperationBudgetOptions.Read` and `.Write` bound the processing time of one
request independently, 30 seconds each by default:

- The budget of a resource or search request starts when the request reaches its
  SCIM endpoint. At that point the provider has not yet asked the access
  resolver or, for `/Me`, the `IScimMeResolver`. A resolver that does not answer
  is canceled when the budget is exhausted.
- It covers authorization, validation of the request including a search filter,
  data access and the creation of the result. A write asks the access resolver
  again immediately before the change, and access withdrawn in the meantime
  rejects it.
- It stops while the provider receives the request body and while it waits for
  admission. These phases have their own limits. The time before and after such
  a pause adds up to the one budget; no step starts a new one.
- Authentication and routing by the host and writing a complete result to the
  connection are not measured.
- Every page of a search is a request of its own and starts a new budget.
- The attempts of the host's EF execution strategy share the one budget of
  their request.
- An exhausted budget returns HTTP 503 without a `scimType`, also when a
  database driver reports the canceled command as a failure of its own. A write
  whose commit is confirmed keeps its result even when its cleanup outlasts the
  budget.
  - The database provider may report the canceled command as a database error, as
    SqlClient does. A database error after the budget is exhausted therefore
    also answers HTTP 503, not HTTP 500. A write whose commit started but was
    not confirmed reports the [database failure](errors.md#database-failures)
    instead.
  - A database error within the budget, such as the provider's own command
    timeout, answers HTTP 500. If both limits are equal, either may answer.
- Bulk has a read budget from request entry through grant resolution, parsing
  and subject binding; it pauses while the body arrives and while admission
  waits. Each operation then has a write budget of its own that starts with the
  authorization preceding its change. Creates that refer to each other share
  one. The access check a planning step runs before a cycle or an error
  attribution has a read budget of its own.

Some provisioning clients close the connection when a response takes longer than
60 seconds. Reception, admission and the budget together have to stay below the
limit of the clients the host serves.
