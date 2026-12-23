# Routes and service address

This reference describes the paths `MapScimProvider` serves and the service
address that resource URLs and stored references use.

## Paths below the mount

`MapScimProvider` owns its route group. A path below it that neither the
provider nor the host maps returns status 404 with a SCIM error. It passes the
same authentication as an unknown resource first. Host routes and host fallbacks
in the group keep precedence.

The provider belongs below its own path, such as `/scim/v2`. A provider mounted
at the application root answers every otherwise unmatched path of the
application. Middleware that acts only when no endpoint matched, such as static
files, then no longer runs for those paths.

## Protocol version segment

The first segment of a path can name another protocol version, such as
`/v1/Users` or `/v3/Groups/1`. When no registered collection serves the path, it
receives HTTP 400 with `scimType` `invalidVers` and the detail "The specified
SCIM protocol version is not supported." Version 2 is the only supported
version.

`MapScimProvider` serves its routes both directly below the mount and behind an
additional `/v2` segment, as section 3.13 allows; a request without the segment
runs as version 2.0. A collection registered as `/v2/...` keeps its own path.
The entry points that map a single feature leave the `/v2` segment to the host.
[RFC 7644 section
3.13](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.13)

A numeric version segment can also belong to a collection name. With the mount
`/scim/v2` and collections `/Staff` and `/v2/Staff`, the respective resource
URLs are `/scim/v2/Staff/A` and `/scim/v2/v2/Staff/A`. Membership writes and
reference filters resolve the actual mounted collection first. A version alias
can identify a target when the registered route leaves it unambiguous.

## Service address

The configured public service base matches the mounted SCIM route, including an
optional version segment such as `/scim/v2`.

The external service base and SET peer endpoints have a host and no userinfo
component. A SCIM client generating an HTTP or HTTPS URI must omit the userinfo
and its separating `@`, including when the userinfo would be empty.

Credentials travel through the connection's authentication mechanism. An `@`
inside a resource path is valid URI data. [RFC 7644 section
7.1](https://www.rfc-editor.org/rfc/rfc7644.html#section-7.1) and [RFC 9110
section 4.2.4](https://www.rfc-editor.org/rfc/rfc9110.html#section-4.2.4).

EF binds the reference base and endpoint mapping to each source inventory when
it is first written. Changing that binding for an existing inventory can change
the meaning of stored relative references. Resource reads, searches and resource
mutations return a SCIM 503 if the configured binding differs from the persisted
one. The requests succeed again once the host restores the matching
configuration.

## Collection endpoints of stored resources

Within a tenant and source, each resource type already in use keeps its
registered collection endpoint. For example, an existing Team at `/Teams` cannot
be read, overwritten or deleted through a new registration at `/Renamed`.
Creation and search also check the endpoint keys of existing resources of that
type. A conflicting registration returns 503. Distinct resource types can have
their own collection paths in the same inventory.
