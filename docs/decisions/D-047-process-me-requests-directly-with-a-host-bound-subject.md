---
id: D-047
status: implemented
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "How the provider answers requests to the /Me alias of the authenticated subject"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-047 -- Process /Me requests directly with a host-bound subject

## Context and Problem Statement

RFC 7644 section 3.11 lets a client use `/Me` as an alias for the resource of
the authenticated subject. A provider may answer HTTP 501, redirect with
HTTP 308 to the resource, or process the request directly. Then "in any
response" the `Location` header MUST be the permanent location of the aliased
resource. RFC 7644 section 3.7.3 also says that a Bulk operation result with
a status outside the 200 range MUST include its `response` body. For
a create through `/Me`, the resource type is at the provider's discretion.
Which resource belongs to the subject is not something a request can tell the
provider safely: a user name, email or first search hit could point to
another person's resource.

How does the provider answer `/Me` requests, and how is the subject's
resource determined?

## Decision Drivers

- `/Me` behaves exactly like the request on the permanent resource, with the
  same authorization, validation and versioning.
- The subject's resource is determined only by a trusted host binding.
- A redirect never applies the change before the client repeats it.
- Every response that has an aliased resource names it, including errors, as
  RFC 7644 section 3.11 requires.

## Considered Options

- Direct processing by default, with an explicit 308 profile
- Redirect with 308 only
- Answer HTTP 501

## Decision Outcome

Chosen option: "Direct processing by default, with an explicit 308 profile",
because clients get a complete answer in one request through the same
pipeline as the resource route, while hosts that prefer redirects can choose
them.

The provisions of this decision are:

- By default the provider processes a `/Me` request directly through the
  ordinary resource pipeline. This needs an `IScimMeResolver` of the host.
  Without one, or with the alias switched off, `/Me` answers HTTP 501. The host
  binds the authenticated subject to one authorized resource in its tenant and
  source; provisioning rights, a client-supplied user name or email, or the
  first search result never replace that binding. A POST through `/Me` needs an
  explicitly released create binding of the subject.
- Every successful direct response, including bodyless ones and an
  asynchronous HTTP 202, carries the permanent location of the aliased
  resource as `Location`, and representations keep that resource's identity.
  `/Me` adds no resource type and no second stored user.
- Every other response to an authenticated subject bound to a resource also
  carries that location. This covers client errors, early input errors,
  HTTP 429 and server errors. Only a response without such a resource
  carries no location, because no aliased resource exists. These are HTTP 401
  without an authenticated subject, HTTP 404 for a subject without a binding
  and HTTP 501 without the alias.
- A trusted host configuration can answer with HTTP 308 to the permanent
  resource after authentication, subject resolution and access checks. The
  redirect applies nothing; resource, journal, mapping and delivery stay as
  they were, and an asynchronous preference is not accepted. Inside Bulk the
  operation result is 308 with `location` and a `response`. The `response`
  is a SCIM message of RFC 7644 section 3.12 with the status `"308"`, the
  status the section lists for redirects.
- A subject without a resource, or a binding that changes before disclosure,
  receives HTTP 404 without a location, also after the write was stored. The
  provider never discloses an address the caller is no longer bound to; the
  host's `/Me` binding rules in the hosting documentation apply.

### Consequences

- Good, because a client can work with `/Me` without knowing its resource
  identifier.
- Good, because no request input can point `/Me` at another subject.
- Bad, because the host has to implement the subject binding.
- Bad, because direct processing needs the same capacity as a normal request,
  while a redirect would hand that cost to the repeated request.

### Confirmation

Checks already performed by the test suites:

- `ScimIdentityJourneyTests.MeRedirect` returns the user's location in
  headers and `meta` for representations and bodyless responses, creates a new
  subject through POST at its location, answers a conditional read with
  HTTP 304 at the user location, removes the bound user on DELETE, and returns
  HTTP 404 without location for another tenant.
- `ScimIdentityJourneyTests.MeRedirect.Device` and `.MeRedirect.Redirect`
  cover device subjects and the 308 profile.
- `ScimIdentityJourneyTests.MeRedirectEffects` leaves every stored row
  unchanged after a 308.
- `ScimAsyncJourneyTests.SubjectAdmission` returns HTTP 404 when the subject
  changes before disclosure. It answers HTTP 202 at the user location for an
  accepted asynchronous PATCH and stores the operation only when accepted.
- `ScimSubjectAliasTests` answers HTTP 501 without a resolver and with the alias
  switched off, both without a location and without an effect.
- `ScimSubjectErrorLocationTests` sends `/Me` requests of a bound subject
  that fail with an early input error, HTTP 429 and HTTP 500. Each answer
  carries the permanent location; a subject without a resource gets none.
- `ScimIdentityJourneyTests.BulkMe` returns the Bulk result of a `/Me`
  operation under the 308 profile with `location` and a `response` whose
  status is `"308"`.
- `ScimIdentityJourneyTests.WriteRelease` keeps the location on the HTTP 503
  of a withheld `/Me` write response.

## Pros and Cons of the Options

### Direct processing by default, with an explicit 308 profile

- Good, because one round trip answers the request.
- Bad, because the provider must keep alias and permanent identity apart in
  every response.

### Redirect with 308 only

- Good, because the provider never processes a request under the alias.
- Bad, because every request needs a second round trip, and clients that do
  not follow redirects for unsafe methods fail.

### Answer HTTP 501

- Good, because no subject binding would be needed.
- Bad, because self-service clients could not use the alias the RFC offers.

## More Information

Subject bindings are described in
[Register subjects](../guides/subject-registration.md).

### Re-evaluation Triggers

- A supported client cannot handle direct `/Me` responses.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner as a decision of the
  project specification before implementation.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-20: Every response to a bound subject carries the permanent location,
  and the Bulk 308 result includes a response. RFC 7644 sections 3.11 and
  3.7.3 require both, and the earlier text omitted both. The code and its
  tests are pending.
- 2026-12-21: The location on every answer of a bound subject and the Bulk
  response for 308 are implemented with their tests.
- 2026-12-24: The provisions name HTTP 501 without a resolver or with the
  alias switched off. The confirmation names the right tests. Behavior is
  unchanged.

### Implementation References

- [tests/Doka.AspNetCore.Scim.Tests/Async/ScimAsyncJourneyTests.SubjectAdmission.cs](../../tests/Doka.AspNetCore.Scim.Tests/Async/ScimAsyncJourneyTests.SubjectAdmission.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimSubjectAliasTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimSubjectAliasTests.cs)
- [docs/guides/subject-registration.md](../guides/subject-registration.md)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.MeRedirect.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.MeRedirect.cs)
- [src/Doka.AspNetCore.Scim/Provisioning/ScimSubjectLocation.cs](../../src/Doka.AspNetCore.Scim/Provisioning/ScimSubjectLocation.cs)
- [src/Doka.Scim.Protocol/Provisioning/ScimResourceOperation.SubjectLocation.cs](../../src/Doka.Scim.Protocol/Provisioning/ScimResourceOperation.SubjectLocation.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimSubjectErrorLocationTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimSubjectErrorLocationTests.cs)
- [tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.BulkMe.cs](../../tests/Doka.AspNetCore.Scim.Tests/Provisioning/ScimIdentityJourneyTests.BulkMe.cs)

### Sources

- [RFC 7644, section 3.11, "/Me" Authenticated Subject Alias](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.11) (primary source; retrieved 2026-10-24). 501, 308 or direct processing with the permanent location in `Location` in any response.
- [RFC 7644, section 3.7.3, Response and Error Handling](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.7.3) (primary source; retrieved 2026-10-24). A Bulk result outside the 200 range MUST include its response body.
