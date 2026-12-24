---
id: D-060
status: implemented
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "Whether the provider accepts resource requests without an authenticated caller"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-060 -- Refuse anonymous resource requests

## Context and Problem Statement

RFC 7644 section 2.2 says that a deployment MAY permit unauthenticated
requests, for example for the self-registration of a user. Section 7.6 then
requires measures against abuse of such requests. The provider authorizes every
operation for a tenant, a source and a channel, which it derives from the
caller. Does the provider accept resource requests without an authenticated
caller?

## Decision Drivers

- Every write and every read has a known caller, tenant and channel.
- An unauthenticated client cannot create or read identity data.
- A host that offers self-registration can still build it.

## Considered Options

- Refuse every anonymous resource request
- Accept anonymous creation as a host option

## Decision Outcome

Chosen option: "Refuse every anonymous resource request", because without a
caller no tenant, source or channel exists that could authorize the request.

The provisions of this decision are:

- The provider does not accept anonymous resource requests. This uses the
  choice RFC 7644 section 2.2 leaves, a case
  [D-058](D-058-never-let-a-record-replace-a-specification-duty.md) allows.
- Every unauthenticated resource request receives HTTP 401, including POST to
  `/Users` and `/Bulk`. No anonymously created user exists, so the
  confirmation of RFC 7644 section 7.6 does not apply.
- An authenticated host component can offer self-registration. It relays the
  request after its own checks.
- Discovery is no resource request.
  [D-046](D-046-publish-service-provider-config-anonymously-and-protect-schemas-and-resource-types.md)
  defines its authentication.

### Consequences

- Good, because no identity data is created or read without a caller.
- Good, because the abuse measures of RFC 7644 section 7.6 have no request to
  cover.
- Bad, because a host with self-registration needs a component of its own.

### Confirmation

Checks already performed by the test suites:

- `ScimHostAuthenticationTests` answers an anonymous POST to `/Users` and
  `/Bulk` with HTTP 401 and stores no user. It also answers an anonymous read
  with HTTP 401.

## Pros and Cons of the Options

### Refuse every anonymous resource request

- Good, because one rule covers every resource endpoint.
- Bad, because self-registration needs a relay.

### Accept anonymous creation as a host option

- Good, because a host could offer self-registration without a relay.
- Bad, because the provider would need a tenant, a source and field rights for
  a caller it does not know.
- Bad, because the provider would have to implement the measures of RFC 7644
  section 7.6.

## More Information

The security controls are described in the
[security design](../security/security-design.md).

### Re-evaluation Triggers

- A supported deployment needs anonymous resource requests in the provider.
- RFC 7644 is updated or obsoleted in sections 2.2 or 7.6.

### Decision History

- 2026-12-24: Decision recorded with status accepted.
- 2026-12-24: Status changed from accepted to implemented.
- 2026-12-24: The rule moved into this record from
  [D-058](D-058-never-let-a-record-replace-a-specification-duty.md). It was
  accepted there on 2026-12-20 and implemented on 2026-12-21. Behavior is
  unchanged.

### Implementation References

- [tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimHostAuthenticationTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimHostAuthenticationTests.cs)

### Sources

- [RFC 7644, section 2.2, Anonymous Requests](https://www.rfc-editor.org/rfc/rfc7644.html#section-2.2) (primary source; retrieved 2026-12-19). A deployment MAY permit unauthenticated requests.
- [RFC 7644, section 7.6, Anonymous Requests](https://www.rfc-editor.org/rfc/rfc7644.html#section-7.6) (primary source; retrieved 2026-10-24). Measures for anonymous requests and the confirmation of anonymously created users.
