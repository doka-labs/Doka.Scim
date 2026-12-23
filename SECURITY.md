# Security policy

Reporting channels, response targets, and disclosure follow the [Doka Labs security policy](https://github.com/doka-labs/.github/blob/main/SECURITY.md). This file adds what applies to Doka.Scim only.

## System and scope

The scope covers the nine packages that `.github/release-policy.json` ships:

- `Doka.Scim`, the schemas, resources and comparison rules;
- `Doka.Scim.Protocol`, the SCIM operations, searches, imports and security
  events without a web server;
- `Doka.AspNetCore.Scim`, the HTTP endpoints for SCIM and REST clients;
- `Doka.EntityFrameworkCore.Scim`, the resource store in the `DbContext` of the
  application;
- `Doka.EntityFrameworkCore.Scim.MySql`, `.PostgreSql`, `.Sqlite` and
  `.SqlServer`, the database adapters;
- `Doka.Scim.Testing`, the test host for applications.

The samples, benchmarks, tests, conformance hosts and release workflows of this
repository are not shipped.

## Threat model and trust boundaries

The [security design](docs/security/security-design.md#trust-boundaries)
describes each boundary:

- B1 provisioning requests: everything a SCIM or REST client sends.
- B2 caller identity and transport: the authenticated principal and the proof of
  a protected connection.
- B3 host configuration: channels, grants, resolvers and options.
- B4 security events: received tokens and the receivers that events are sent to.
- B5 import files: the rows of a CSV or JSON file.
- B6 storage and keys: the application database and the Data Protection key
  ring.
- B7 logs, audit and telemetry: what the provider reports about its work.
- B8 package supply: the packages on nuget.org.

## Security invariants

1. The provider processes a request only over TLS 1.2 or 1.3 or a path that the
   host confirms, and only for an authenticated caller, except for the public
   discovery documents ([assurance
   case](docs/security/security-design.md#requests-are-secured-and-authenticated-first)).
2. The tenant, source and channel of an operation come from the host's
   configuration for the caller, never from a value in the request ([assurance
   case](docs/security/security-design.md#callers-stay-in-their-tenant-source-and-channel)).
3. A caller reads, searches and changes only the resources and fields that both
   its channel and the host grant ([assurance
   case](docs/security/security-design.md#operations-stay-within-their-grants)).
4. Request values reach the database only as command parameters ([assurance
   case](docs/security/security-design.md#request-values-stay-out-of-the-sql-text)).
5. A password is stored only as a salted Argon2id verifier, is never returned,
   and cannot be found by a search ([assurance
   case](docs/security/security-design.md#passwords-stay-verifiers)).
6. A changed pagination cursor or key envelope is rejected, and a cursor works
   only for the caller and search it was issued for ([assurance
   case](docs/security/security-design.md#sealed-state-cannot-be-altered)).
7. A security event token takes effect only after its algorithm, signature,
   issuer, audience and events have been checked as a whole ([assurance
   case](docs/security/security-design.md#security-events-are-accepted-only-as-a-whole)).
8. Security events are sent only to the HTTPS endpoint that the host configured,
   without following redirects ([assurance
   case](docs/security/security-design.md#events-go-only-to-the-configured-receiver)).
9. Request size, nesting, operation count and search rate are limited by default
   ([assurance
   case](docs/security/security-design.md#request-work-is-bounded-by-default)).
10. Audit observations carry no attribute or filter values ([assurance
    case](docs/security/security-design.md#audit-observations-carry-no-values)).

## Reportable findings and severity context

Severities follow the qualitative scale of
[CVSS](https://www.first.org/cvss/v3.1/specification-document#Qualitative-Severity-Rating-Scale).

| Finding | Severity | Reason |
| --- | --- | --- |
| A protected operation runs without an authenticated caller | Critical | breaks invariant 1; anyone can read or change identities |
| The provider processes a request that arrived over an unconfirmed plaintext connection | High | breaks invariant 1; credentials and personal data can be read in transit |
| A caller reads or changes a resource of another tenant, source or channel | Critical | breaks invariant 2 and the separation of customers |
| A caller reads or changes a field or resource outside its grants | High | breaks invariant 3; a client can raise rights or read personal data |
| Results, counts or errors of a search reveal the value of a field the caller cannot read, or confirm a password | High | breaks invariants 3 and 5 through repeated questions |
| A request value reaches the SQL text of a command instead of a parameter | Critical | breaks invariant 4; a client can change the statement |
| A clear-text password appears in the database, the journal, a response or an audit observation | High | breaks invariant 5; the password may be valid elsewhere |
| A changed or foreign cursor is accepted | High | breaks invariant 6 and the authorization of the search |
| A forged, altered or partly unknown security event token takes effect | High | breaks invariant 7; an attacker can cause changes in the name of the issuer |
| A request or a redirect changes the address that security events are sent to | High | breaks invariant 8; identity data reaches an attacker |
| A request exceeds a documented default limit and is still processed | Medium | breaks invariant 9; one client can exhaust the host |
| An audit observation contains an attribute or filter value | Medium | breaks invariant 10 and discloses personal data to log readers |
| Two user names that are equal under the documented comparison coexist in one source | Medium | an application can resolve the name to the wrong account |
| An import file changes fields outside the grants of its channel, or a run passes its removal safeguard | High | breaks invariant 3; one faulty file can disable many accounts |
| A published package differs from the source of its signed tag | Critical | the supply chain no longer proves what applications run |

## Exclusions and ownership

- B1: what a client does within the grants the host gave it, also when its
  credentials were stolen; the host issues, limits and revokes them.
- B2: the validation of token signatures and client credentials, and the truth
  of what a registered proxy authority confirms; both are code or configuration
  of the host.
- B3: grants, channels and resolvers that allow more than intended, and limits
  the host raises or disables.
- B4: the choice of the event receiver, including addresses in internal
  networks, and what the receiver does with an event.
- B5: the origin, content and size of an import file; the host decides which
  files it runs.
- B6: access to the database, its backups and the key ring. Attributes other
  than protected credentials are stored in clear text for the application to
  use.
- B7: request logs of ASP.NET Core, proxies and the application, and the access
  to every log and telemetry system.
- B8: vulnerabilities of .NET, EF Core, the database engines and other
  dependencies belong to their projects; the application updates its runtime.

## Limitations and compensating controls

- The provider does not check the version of the ASP.NET Core runtime, and
  versions before 10.0.16 do not cut off a slow HTTP/2 body reliably; the
  [secure deployment
  requirements](docs/security/security-design.md#secure-deployment-requirements)
  name the runtime to use.
- User names that only look alike, such as a Latin and a Cyrillic letter, are
  different names; an application that shows them to people needs its own check.
- Reading an import file has no size limit; the host limits the file before it
  passes it on.
- The log entry of an unhandled failure contains the exception, whose text can
  name stored values; restrict access to that log.
- Further functional limits are listed in the
  [limitations](docs/limitations.md).

## Supported versions

Which versions receive security fixes is stated in [Support and
qualification](docs/support-and-qualification.md#maintenance).
