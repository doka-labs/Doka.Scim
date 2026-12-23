# The /Me alias

This reference describes how the provider checks the binding of `/Me` and how it
redirects to the bound resource. [Register an authenticated subject through
/Me](../guides/subject-registration.md) shows how a host authorizes a subject.

## Availability

The descriptor's `Me` property, set to false, disables a visible subject alias;
its requests receive HTTP 501. SCIM defines no standard ServiceProviderConfig
member for this alias. Unbound subjects still follow the host's
identity-resolution policy. [The subject
alias](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.11)

## Binding checks of a write

For direct PUT, PATCH and DELETE on an existing subject the provider resolves
the binding and operation grant again. It does so after admission and before
calling the store.

When accepting a deferred change to an existing subject, it repeats the same
check before saving the operation. The worker checks the subject again before
execution, including the stable subject key even when the resource ID is
unchanged.

Before returning the accepted operation's address or a result completed during
the HTTP wait window, the provider checks the binding again. The create resolver
may then identify the resource reserved for this registration. A different
subject key or target hides the address and result with HTTP 404. Any change
already committed by the worker remains recorded.

The resolver returns the current permissions on each call. A host whose
authorization changes require transactional serialization must coordinate that
policy with its store. [RFC 7644 section
3.11](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.11) and [section
7.7](https://www.rfc-editor.org/rfc/rfc7644.html#section-7.7).

## Address in an error response

For a malformed direct PUT or PATCH, the provider uses
`IScimSubjectRedirectStore` to check the live target and its method-specific
grant. Only then does the error include the permanent Location. The EF store
supplies this check. A custom store without this verifier can still process
direct writes. Its early input errors omit the unverified address.

The original input error remains HTTP 400 when the bound target has been deleted
or the caller's object grant has been withdrawn. HTTP 429 and server errors
after the binding check carry the bound address without the store check. An
input error found before the operation, such as a PUT with `Content-Range`,
resolves the binding once more within an operation budget of its own.

## Permanent redirects

`ScimMeBinding.RedirectToResource` redirects a trusted, uniquely bound existing
subject. The active `IScimResourceService` must implement
`IScimSubjectRedirectStore` to verify the current object for the specific HTTP
method before returning its Location. The EF store implements this check.

A custom store checks tenant, source, resource type, permanent ID and the
applicable object grant without applying the operation. The host rechecks its
subject and access bindings before releasing the redirect.

Self-registration through POST uses direct processing because a new subject has
no existing item URI that accepts a SCIM create. [RFC 7644 section
3.11](https://www.rfc-editor.org/rfc/rfc7644.html#section-3.11).

The redirect answers GET, HEAD, PUT, PATCH and DELETE with HTTP 308 and an empty
body. Its Location is the permanent address of the bound resource followed by
the unchanged query string of the request. The address comes from the configured
service base and the verified binding, never from the request host.

`Cache-Control: no-store` keeps an intermediary from replaying one subject's
destination to another caller. A POST to a redirecting subject, and a subject
without a resource, receive HTTP 404 without a Location.

The redirect applies nothing. Resource, journal, mapping and delivery rows stay
as they were. The client repeats the request with the same method, body and
preconditions at the Location. A `Prefer: respond-async` request is redirected
the same way: no operation is accepted, and the response carries neither
`Set-Txn` nor `Preference-Applied`.

## Location of an accepted request

With direct processing, an asynchronously accepted PUT, PATCH or DELETE of the
bound subject answers HTTP 202 with an empty body. The response carries the
permanent resource address as its Location, `Set-Txn` and `Preference-Applied`.
An asynchronously accepted POST of an unbound subject answers the same way with
the address its reserved identifier gives the created resource. The completion
event still reports the outcome; a later read of that address does not.
