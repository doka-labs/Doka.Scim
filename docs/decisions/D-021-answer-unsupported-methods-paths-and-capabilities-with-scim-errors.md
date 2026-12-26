---
id: D-021
status: implemented
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Responses to unsupported methods, unknown paths, disabled capabilities and discovery parameters"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-021 -- Answer unsupported methods, paths and capabilities with SCIM errors

## Context and Problem Statement

RFC 7644 defines the SCIM endpoints, their methods and the error body of section
3.12. It lets a provider declare optional features such as filter, sort or Bulk
as unsupported in `/ServiceProviderConfig`. It does not define which status a
provider returns in several cases. These are a known HTTP method an endpoint
does not offer, an unknown method, and a path below the provider that no
endpoint serves. A switched-off feature that a request still uses is another
case. For discovery endpoints, RFC 7644 section 4 says that filtering, sorting
and pagination SHALL be ignored and that a filter SHOULD receive HTTP 403. It
does not define the answer to other query parameters.

Which response does each of these cases receive?

## Decision Drivers

- A SCIM client receives a SCIM error body wherever the provider answers, so
  it can parse every failure the same way.
- The status tells the client whether the method, the path or the feature is
  the problem.
- Routes of the host in the same group keep the behavior the host chose.
- Authentication is judged before a client learns anything about the path.
- Discovery never filters and publishes the limits that actually apply.

## Considered Options

- Distinct statuses with a SCIM error body for each case
- Leave unsupported methods and unknown paths to the framework defaults

## Decision Outcome

Chosen option: "Distinct statuses with a SCIM error body for each case", because
a client receives a parseable SCIM error that names the kind of problem. Host
routes keep their own framework behavior.

The provisions of this decision are:

- A switched-off operation or parameter on a routed endpoint, such as a filter
  when filter is disabled, returns HTTP 501 with a SCIM error.
- A known HTTP method an endpoint does not offer returns HTTP 405 with an
  `Allow` header and a SCIM error; HEAD returns the same status and headers
  without a body. An unknown method returns HTTP 501 with a SCIM error. HEAD
  and OPTIONS are supported; OPTIONS returns HTTP 204 with `Allow`.
- The push and poll endpoints for security events follow the same method
  rules. Their other failures carry a SCIM error body too. Only the HTTP 400 of
  a refused SET keeps the `err` and `description` body of RFC 8935 section 2.3.
- The detail of every HTTP 500 names the failed step, the next step for the
  client and a correlation ID. RFC 7644 section 3.12 asks for debugging advice
  with SHOULD. The cause stays in the log of the host.
- A body-less framework HTTP 405 stays limited to method-restricted
  routes of the host inside the provider group.
- A path below the mounted provider group that neither the provider nor the host
  serves returns HTTP 404 with a SCIM error. This follows the same
  authentication as an unknown resource. An anonymous caller receives the
  authentication challenge. Host routes and host fallbacks in the group take
  precedence. A provider mounted at the application root answers every otherwise
  unserved path of the application, so the guide recommends a base path of its
  own.
- A `filter` parameter on a discovery endpoint returns HTTP 403 without
  `scimType`, in any letter case and when repeated. RFC 7644 section 4 says
  that the query parameters of section 3.4.2 SHALL be ignored there. This
  covers sort, pagination, `attributes` and `excludedAttributes`, alone or
  together; they never change the discovery response and never cause an
  error. Unknown parameters on resource endpoints are ignored.
- `filter.maxResults` equals the effective maximum page size. When the
  searchable types have different maximums, it is the largest of them.
- Only protocol version 2.0 exists. RFC 7644 section 3.13 lets the base URL
  carry a version segment. `MapScimProvider` serves a request with the segment
  `v2` before the resource endpoint. A host that maps endpoints one by one
  serves only the paths it maps. A request without a segment is served with
  version 2.0, the most recent version, as section 3.13 asks with SHOULD. A
  request naming another version is rejected with a SCIM error.

### Consequences

- Good, because every provider failure has a SCIM error body and a status
  that separates method, path and feature problems.
- Good, because clients learn the allowed methods from `Allow`.
- Bad, because a provider mounted at the application root takes over the
  404 responses of the whole application.
- Bad, because ignored discovery and unknown parameters give a client no
  feedback that its parameter had no effect.
- Bad, because the provider routes requests with and without the version
  segment, instead of treating the segment as part of the mount path.

### Confirmation

Checks already performed by the test suites:

- `ScimCapabilityOptOutTests`: a filter or sort on a collection whose feature
  is switched off returns HTTP 501.
- `ScimSetMethodTests`: on the event routes a wrong method returns HTTP 405 with
  `Allow` and a SCIM error. HEAD returns HTTP 405 with `Allow` and no body, and
  OPTIONS returns HTTP 204 with `Allow`. An unknown method returns HTTP 501 with
  a SCIM error. Authentication, transport and feed checks come before the method
  is judged.
- `ScimSetMethodTests` and `ScimSetDeliveryTests` read a SCIM error from HTTP
  400, 401, 403, 404 and 415 of the event routes.
- `ScimUnhandledFailureTests` and `ScimDatabaseFailureTests` read the advice of
  HTTP 500 and find its correlation ID in the log.
- `ScimAsyncJourneyTests.ItemRoutes`: a DELETE on a completion location
  returns HTTP 405 with the `Allow` header of OPTIONS.
- `ScimUnknownEndpointTests`: an unknown path returns the body of an unknown
  resource. An anonymous caller receives HTTP 401 like for an unknown resource.
  HEAD returns HTTP 404 without body. A host route restricted to POST keeps the
  framework HTTP 405.
- `SchemaDiscoveryTests.Schemas`: a `filter` on discovery returns HTTP 403
  without `scimType`, also when repeated.
- `ScimDefaultCapabilitiesTests`: without a searchable collection the service
  maximum is published as `filter.maxResults`.
- `ScimSearchHttpTests.DefaultPaginationDiscovery`: with different limits per
  type, the largest maximum is published as `filter.maxResults`.
- `ScimSearchHttpTests.BasePath`: repeated unknown parameters return the stored
  user. Endpoints that a host maps one by one answer HTTP 404 on a version path
  the host did not map.

- `SchemaDiscoveryTests.Projection` returns the full response with HTTP 200
  for `attributes`, `excludedAttributes` and both together on the discovery
  endpoints.

- `ScimUnknownEndpointTests` returns the same user for `/Users/{id}` and
  `/v2/Users/{id}` under one mount, and HTTP 400 `invalidVers` for a foreign
  version such as `/v3/Groups/1`. A collection registered as `/v2/Staff`
  keeps its own path next to the alias of `/Staff`.

## Pros and Cons of the Options

### Distinct statuses with a SCIM error body for each case

- Good, because the error format is uniform across all provider responses.
- Good, because 405 and 501 separate a method the endpoint does not offer
  from a method or feature the provider does not implement.
- Bad, because the provider has to answer paths and methods the framework
  would otherwise handle.

### Leave unsupported methods and unknown paths to the framework defaults

- Good, because no provider code would be involved.
- Bad, because the framework answers with an empty body, so SCIM clients
  receive failures they cannot parse as SCIM errors.
- Bad, because an unknown path would answer before authentication differently
  from an unknown resource, which reveals which paths exist.

## More Information

The media types of all these responses follow
[D-020](D-020-accept-both-json-media-types-and-read-every-body-as-utf-8.md).

### Re-evaluation Triggers

- A supported client relies on HTTP 404 or HTTP 405 where this record returns
  another status.
- A later SCIM version defines version routing or statuses for these cases.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner as closed decisions of the project
  specification. On 2026-11-03 this covered the method matrix, disabled
  capabilities and discovery parameters. On 2026-12-06 it covered the default
  catalog, unknown paths and the event endpoints.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-20: A request without the version segment is served with version 2.0,
  as RFC 7644 section 3.13 asks; the earlier text answered it with HTTP 404.
- 2026-12-20: Projection parameters on discovery endpoints are ignored, as RFC
  7644 section 4 requires. Both changes and their tests are pending.
- 2026-12-21: Ignored projection parameters on discovery are implemented with
  their tests. Version routing without a segment stays pending.
- 2026-12-21: Version routing with and without the segment is implemented
  with its tests.
- 2026-12-24: The default catalog moved to
  [D-062](D-062-publish-the-mounted-endpoints-as-default-catalog.md). The
  version rule names `MapScimProvider`. Behavior is unchanged.
- 2026-12-24: HTTP 500 carries advice and a correlation ID, and the event
  routes explain their failures in a SCIM error. Before, HTTP 500 named only
  the failed step and most event failures had no body.
- 2026-12-24: The record states `filter.maxResults` for types with different
  maximums. Behavior is unchanged.

### Implementation References

- [src/Doka.AspNetCore.Scim/ScimMethodResponse.cs](../../src/Doka.AspNetCore.Scim/ScimMethodResponse.cs)
- [src/Doka.AspNetCore.Scim/Hosting/ScimUnknownEndpoint.cs](../../src/Doka.AspNetCore.Scim/Hosting/ScimUnknownEndpoint.cs)
- [src/Doka.Scim.Protocol/Discovery/ScimUnknownPath.cs](../../src/Doka.Scim.Protocol/Discovery/ScimUnknownPath.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimUnknownEndpointTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimUnknownEndpointTests.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Events/ScimSetMethodTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Events/ScimSetMethodTests.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimCapabilityOptOutTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimCapabilityOptOutTests.cs)
- [tests/Doka.AspNetCore.Scim.Tests/SchemaDiscoveryTests.Projection.cs](../../tests/Doka.AspNetCore.Scim.Tests/SchemaDiscoveryTests.Projection.cs)
- [src/Doka.AspNetCore.Scim/ScimProviderExtensions.cs](../../src/Doka.AspNetCore.Scim/ScimProviderExtensions.cs)

### Sources

- [RFC 8935, section 2.3, Failure Response](https://www.rfc-editor.org/rfc/rfc8935.html#section-2.3) (primary source; retrieved 2026-12-24). The `err` and `description` members of a refused SET.
- [RFC 7644, section 3.12, HTTP Status and Error Response Handling](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.12) (primary source; retrieved 2026-10-24). The SCIM error body and its status codes.
- [RFC 7644, section 4, Service Provider Configuration Endpoints](https://www.rfc-editor.org/rfc/rfc7644.html#section-4) (primary source; retrieved 2026-10-24). Query parameters on discovery SHALL be ignored, a filter SHOULD receive HTTP 403.
- [RFC 7644, section 3.13, SCIM Protocol Versioning](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.13) (primary source; retrieved 2026-10-24). Without a version segment the provider SHOULD use the most recent version.
- [RFC 9110, section 15.5.6, 405 Method Not Allowed](https://www.rfc-editor.org/rfc/rfc9110.html#section-15.5.6) (primary source; retrieved 2026-12-15). The origin server MUST generate an `Allow` header field.
- [RFC 9110, section 15.6.2, 501 Not Implemented](https://www.rfc-editor.org/rfc/rfc9110.html#section-15.6.2) (primary source; retrieved 2026-12-15). The appropriate response when the server does not recognize the request method.
