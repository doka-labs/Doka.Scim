# Roadmap

This roadmap describes intent, not a commitment. Items can change or be dropped; commitments are made only in [Support and qualification](docs/support-and-qualification.md).

Last reviewed on 2026-12-23. The direction and the non-goals cover at least the twelve months after that date.

## Direction

### The first stable release

Version 10.0.0 publishes the nine packages for .NET 10 and EF Core 10. The
[changelog](CHANGELOG.md) lists what it contains.

### Password equality searches

A minor version of 10.x answers `password eq` filters of RFC 7643 section
4.1.1 for callers with an explicit grant. The grant and the candidate budgets
exist
([D-032](docs/decisions/D-032-gate-password-equality-searches-by-grant-and-candidate-budgets.md)).
What remains is a protected search state that is qualified on every supported
database
([D-035](docs/decisions/D-035-keep-protected-password-search-state-in-the-ef-store.md)).

## Explicit non-goals

- **General relaxation of the RFCs for single clients:** a convention that the
  RFCs do not allow stays limited to a named profile or agreement of one
  channel
  ([D-027](docs/decisions/D-027-limit-client-conventions-to-named-profiles-and-agreements.md)).
- **A store outside a relational EF Core context:** a SCIM change and the
  effects of the application share one database transaction
  ([D-002](docs/decisions/D-002-persist-resources-in-the-host-dbcontext.md)).
- **An identity provider:** the application authenticates its clients, and the
  library issues no access tokens.
- **Input paths beside SCIM:** every channel runs as a configured SCIM client,
  so that field rights and history apply everywhere
  ([D-054](docs/decisions/D-054-route-every-input-channel-through-scim-as-a-configured-client.md)).

## Review triggers

- A new major version of .NET or of EF Core.
- A new or revised RFC for SCIM or for Security Event Tokens.
- Evidence for HTTP/3 on Linux with `libmsquic`, including how a slow request
  body ends. Until then the provider is not qualified over HTTP/3
  ([D-006](docs/decisions/D-006-rely-on-kestrel-for-slow-request-bodies.md)).
- A request for one of the non-goals with a use case the current packages
  cannot serve.
