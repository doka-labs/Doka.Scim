---
id: D-006
status: implemented
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Protection against request bodies that arrive slower than a minimum rate"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-006 -- Rely on Kestrel for slow request bodies

## Context and Problem Statement

A client can declare a large request body and then send it very slowly. Such a
request holds a connection, a stream and possibly an admission permit without
doing useful work. The provider reads bodies for resource writes, PATCH, POST
search and Bulk. Which component ends a body that arrives too slowly, and what
does that require of the host's ASP.NET Core version?

## Decision Drivers

- A slow body is ended before the provider acts on it, for HTTP/1.1 and HTTP/2.
- On HTTP/2 a slow stream must not keep a connection alive while faster
  streams on it keep the connection above the rate.
- The provider adds no second, competing rate limit to the one the server
  already applies.
- The provider keeps an overall reception deadline of its own for content
  that arrives at an acceptable rate but never completes.
- Every HTTP error response carries a SCIM error body, as RFC 7644 section
  3.12 requires with MUST.

## Considered Options

- Kestrel minimum body data rate on ASP.NET Core 10.0.16 or later
- Own body rate measurement in the provider
- Only the provider's reception deadline

## Decision Outcome

Chosen option: "Kestrel minimum body data rate on ASP.NET Core 10.0.16 or
later", because Kestrel enforces `MinRequestBodyDataRate` while it receives the
body, before the provider acts on it, and since ASP.NET Core 10.0.16 it resets
only the slow HTTP/2 stream instead of judging the whole connection.

The provisions of this decision are:

- Kestrel's `MinRequestBodyDataRate` ends a slow body before the provider
  acts on it.
- On HTTP/1.1 the 408 response to a slow body carries a SCIM error body with
  the schema `urn:ietf:params:scim:api:messages:2.0:Error` and the status
  `"408"`. A bare 408 without that body does not satisfy RFC 7644 section
  3.12.
- On HTTP/2 the slow stream is reset with `RST_STREAM`. No HTTP response
  exists on a reset stream, so no error body applies.
- `ScimRequestBodyOptions.MaximumReceptionTime` bounds complete reception
  and decoding in the provider.

### Consequences

- Good, because HTTP/1.1 answers a slow body with a SCIM 408 error. HTTP/2
  resets only the slow stream with `RST_STREAM` and `INTERNAL_ERROR`; other
  streams on the same connection continue, and no partial write takes effect.
- Good, because `ScimRequestBodyOptions.MaximumReceptionTime`, 300 seconds by
  default, still bounds complete reception and decoding in the provider.
- Good, because `UseScimKestrelHosting` exposes the effective native limits
  through `ScimKestrelLimits` for inspection.
- Bad, because the protection depends on the host's runtime: on ASP.NET Core 10
  before 10.0.16 Kestrel enforced the rate per connection, and the provider
  does not check the running version.
- Bad, because the rate is a listener-wide server setting that also applies to
  other applications on the same listener.

### Confirmation

- `tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimSlowBodyTests.cs` sends bodies
  slower than the minimum rate on HTTP/1.1 and HTTP/2 to each body-reading
  entry point and expects 408 or a stream reset without effect; its positive
  cases complete a body under the rate and create the User, and its
  multiplexing case keeps an earlier User when another stream is slow. These
  tests use real time because the rate is a real-time limit of Kestrel.
  On HTTP/1.1 they assert the SCIM media type, the error schema and the
  status `"408"` in the body.
- The tests require an ASP.NET Core runtime of 10.0.16 or later; the
  development machine used on 2026-12-10 had Microsoft.AspNetCore.App 10.0.16
  installed.

- Removing the code in `ScimEndpointGuard` that writes the body makes the
  HTTP/1.1 slow-body tests fail.

## Pros and Cons of the Options

### Kestrel minimum body data rate on ASP.NET Core 10.0.16 or later

- Good, because the server ends a slow body before any write takes effect.
- Good, because the patched release also contains the fixes for
  CVE-2026-133296 and CVE-2026-128145.
- Bad, because hosts have to keep their runtime at or above the patched
  release.

### Own body rate measurement in the provider

- Good, because it would not depend on the server version.
- Bad, because it would only start once the provider reads, after the server
  has already accepted the stream, and would duplicate a server limit with
  different timing.
- Bad, because it would not cover requests to other routes on the same
  listener.

### Only the provider's reception deadline

- Good, because it needs no server configuration.
- Bad, because a client could hold a stream for the full deadline of 300
  seconds by trickling bytes.

## More Information

The native limits and the provider's own reception and operation budgets are
described in [Body data rate](../reference/request-limits.md#body-data-rate).

### Re-evaluation Triggers

- A later ASP.NET Core release changes how Kestrel enforces the minimum body
  data rate.
- HTTP/3 is qualified for the provider; it is not enabled by default and not
  covered by this decision.

### Decision History

- 2026-12-10: Decision recorded with status proposed.
- 2026-12-11: Status changed from proposed to accepted.
- 2026-12-11: Acceptance given by Dominic Kalkbrenner in the review of the repository standards.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-20: The HTTP/1.1 408 for a slow body must carry a SCIM error body, as
  RFC 7644 section 3.12 requires. The earlier text accepted the bare Kestrel
  408. The body and its test are pending.
- 2026-12-21: The SCIM error body on the HTTP/1.1 408 is implemented with
  its test.
- 2026-12-24: The text says that SCIM code runs before Kestrel ends a slow
  body, but no write takes effect. The advisory of CVE-2026-128145 is a source.

### Implementation References

- [src/Doka.AspNetCore.Scim/Hosting/ScimHostingLimits.cs](../../src/Doka.AspNetCore.Scim/Hosting/ScimHostingLimits.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimSlowBodyTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimSlowBodyTests.cs)
- [src/Doka.AspNetCore.Scim/Hosting/ScimEndpointGuard.cs](../../src/Doka.AspNetCore.Scim/Hosting/ScimEndpointGuard.cs)

### Sources

- [Microsoft Security Advisory CVE-2026-128145, .NET Denial of Service Vulnerability](https://github.com/dotnet/announcements/issues/527) (primary source; retrieved 2026-12-24). Lists 10.0.16 as the patched .NET 10 runtime.
- [Microsoft Security Advisory CVE-2026-133296, ASP.NET Core Denial of Service Vulnerability](https://github.com/dotnet/announcements/issues/540) (primary source; retrieved 2026-12-10). States that slow streams could evade the HTTP/2 and HTTP/3 minimum body data rate and lists 10.0.16 as the patched .NET 10 runtime.
- [RFC 7644, section 3.12, HTTP Status and Error Response Handling](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.12) (primary source; retrieved 2026-10-24). Implementers MUST return errors in a JSON body.
