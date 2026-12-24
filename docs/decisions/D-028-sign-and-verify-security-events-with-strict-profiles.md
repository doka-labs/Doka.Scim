---
id: D-028
status: implemented
date: 2026-12-24
decision-makers: ["Dominic Kalkbrenner"]
consulted: []
informed: ["@doka-labs/core-maintainers"]
scope: "JOSE library, preferred signing and encryption profiles, and the validation of event identifiers in SCIM security event tokens"
supersedes: []
superseded-by: []
amends: []
amended-by: []
madr-version: "4.0.0"
doka-profile-version: "1.0"
---

# D-028 -- Sign and verify security events with strict profiles

## Context and Problem Statement

RFC 9967 carries SCIM events as security event tokens (SET, RFC 8417), which
are JWTs signed with JWS and optionally encrypted with JWE. RFC 8935 and
RFC 8936 deliver them by push and poll. The provider issues and receives
these tokens. RFC 9967 defines twelve event URIs for feed, provisioning and asynchronous completion events,
and RFC 8417 lets a token
carry several event descriptions. None of these documents chooses a JOSE
library, a default signing algorithm or a default encryption profile, or says
what a receiver does with an event URI it does not know.

Which JOSE library, which default algorithms, and which event validation does
the provider use?

## Decision Drivers

- One maintained JOSE implementation from an official vendor, with no second
  backend to keep in step.
- Defaults that are widely supported, use current algorithms, and never infer
  an algorithm from a token header or a bare key type.
- A receiver never acts on part of a token it does not fully understand, and
  never acknowledges processing it did not do.
- Hosts and counterparties can agree on exceptions explicitly.

## Considered Options

- Microsoft IdentityModel with ES256 signatures, RSA-OAEP-256 with
  A256CBC-HS512 encryption and strict whole-token event validation
- Microsoft IdentityModel with RS256 signatures and tolerant handling of
  unknown event URIs
- A dedicated third-party JOSE library

## Decision Outcome

Chosen option: "Microsoft IdentityModel with ES256 signatures, RSA-OAEP-256
with A256CBC-HS512 encryption and strict whole-token event validation",
because it uses the vendor library that ASP.NET Core JWT bearer
authentication is built on, defaults to algorithms every common JOSE stack supports, and
rejects tokens it cannot fully validate.

The provisions of this decision are:

- `Microsoft.IdentityModel.JsonWebTokens` is the only JOSE library of the
  provider.
- New outgoing signing configurations default to ES256 (P-256 with SHA-256).
  Explicitly configured PS256, RS256 and other permitted host profiles stay
  possible; the algorithm always comes from the trusted configuration, never
  from the token header or the key type alone.
- New explicitly encrypted SET bindings default to RSA-OAEP-256 with
  A256CBC-HS512. RSA-OAEP-256 with A256GCM and ephemeral P-256 ECDH-ES with
  A256KW and A256GCM remain selectable per binding.
- A received token is validated as a whole: every event URI must be known and
  its payload must match its profile, and at least one known event must be
  present. An unknown URI rejects the whole token without any partial effect;
  push answers HTTP 400 `invalid_request` and poll reports it under `setErrs`
  for its `jti`. A trusted profile alternative can ignore specifically agreed
  supplemental URIs after the known descriptions validated. Unknown JWT claims
  are handled separately from event URIs.

### Consequences

- Good, because one library covers signing, encryption and validation, and
  security fixes come with the platform's servicing.
- Good, because the defaults interoperate with common receivers and avoid RSA
  PKCS#1 v1.5 key transport.
- Good, because a receiver either processes a token completely or rejects it.
- Bad, because a publisher that adds a new event URI cannot reach the
  provider until the URI is agreed as a supplement or supported.
- Bad, because the provider depends on the release cadence of the Microsoft
  IdentityModel packages.

### Confirmation

Checks already performed by the test suites:

- `ScimSetEnvelopeTests` signs with ES256 and verifies the registered claims,
  rejects claims outside the SCIM event profile and event keys that are not
  absolute URIs with HTTP 400, rejects an unknown event URI beside a known one
  with HTTP 400 by default, and accepts the same token when the unknown URI is
  agreed as a dispensable supplement.
- `ScimAsyncJourneyTests.EventRegistry` advertises exactly the registered
  event URIs and verifies the payload of each registered event.
- `ScimSetProfileTests` covers the encryption profiles.
- `ScimSetPollTests` and `ScimSetDeliveryTests.Poll` cover errors that a
  receiver reports in `setErrs`.

## Pros and Cons of the Options

### Microsoft IdentityModel with ES256 signatures, RSA-OAEP-256 with A256CBC-HS512 encryption and strict whole-token event validation

- Good, because the library is an official vendor SDK that ASP.NET Core JWT
  bearer authentication is built on.
- Good, because ES256 keys and signatures are small and every common JOSE
  stack verifies them.
- Good, because strict validation makes every acknowledgement mean that the
  whole token was understood.
- Bad, because new event types need a code or configuration change before they
  are accepted.

### Microsoft IdentityModel with RS256 signatures and tolerant handling of unknown event URIs

RS256 is the signature algorithm most identity providers publish in their key
sets, and a tolerant receiver processes the events it knows and skips the
rest.

- Good, because RS256 keys can be reused from existing JWT signing setups
  without a new key type.
- Good, because a publisher can add an event URI without first agreeing it
  with every receiver.
- Bad, because RSA signatures and keys are several times larger than ES256,
  and a 2048-bit RSA key gives less security margin than P-256.
- Bad, because a push or poll acknowledgement would also cover events the
  receiver skipped, and RFC 8935 and RFC 8936 let the publisher forget an
  acknowledged token, so a skipped event is lost without notice.

### A dedicated third-party JOSE library

Several open source JOSE libraries for .NET cover more JWS and JWE algorithms
and serializations than the vendor library.

- Good, because more algorithms and the JSON serialization would be
  available for unusual counterparties.
- Bad, because it adds a third-party dependency and a second token stack next
  to the vendor library that ASP.NET Core JWT bearer authentication already
  uses, with its own security fixes to track.
- Bad, because no event of RFC 9967 needs an algorithm the vendor library
  lacks.

## More Information

The delivery of outgoing events is described in the
[SET push guide](../guides/set-push.md). The order of outgoing feed items is
recorded in
[D-012](D-012-assign-the-set-feed-order-after-the-publication-commits.md).

### Re-evaluation Triggers

- A supported counterparty cannot use ES256 or the default encryption
  profile.
- Microsoft IdentityModel stops supporting an algorithm in use.
- A registry update adds SCIM event URIs.

### Decision History

- 2026-12-15: Decision recorded with status accepted.
- 2026-12-15: Accepted by Dominic Kalkbrenner as closed decisions of
  the project specification: the library selection, the ES256 default and the
  strict event validation on 2026-10-31, and the preferred encryption profile
  on 2026-11-03.
- 2026-12-17: Status changed from accepted to implemented.
- 2026-12-17: Implementation confirmed by the checks under Confirmation in the test suites run on 2026-12-17.
- 2026-12-24: The confirmation names the tests of encryption and of `setErrs`.

### Implementation References

- [src/Doka.Scim.Protocol/Async/ScimSetCodec.Verification.cs](../../src/Doka.Scim.Protocol/Async/ScimSetCodec.Verification.cs)
- [src/Doka.Scim.Protocol/Async/ScimSetEventPolicy.cs](../../src/Doka.Scim.Protocol/Async/ScimSetEventPolicy.cs)
- [src/Doka.Scim.Protocol/Async/ScimSetEncryptionProfile.cs](../../src/Doka.Scim.Protocol/Async/ScimSetEncryptionProfile.cs)
- [src/Doka.Scim.Protocol/Events/ScimSetFeedGrant.cs](../../src/Doka.Scim.Protocol/Events/ScimSetFeedGrant.cs)
- [tests/Doka.Scim.Protocol.Tests/Events/ScimSetEnvelopeTests.cs](../../tests/Doka.Scim.Protocol.Tests/Events/ScimSetEnvelopeTests.cs)

### Sources

- [RFC 9967, System for Cross-Domain Identity Management (SCIM) Profile for Security Event Tokens (SETs)](https://www.rfc-editor.org/rfc/rfc9967.html) (primary source; retrieved 2026-10-24). Event URIs and payloads.
- [RFC 8417, Security Event Token (SET)](https://www.rfc-editor.org/rfc/rfc8417.html) (primary source; retrieved 2026-12-15). A token can carry several event descriptions.
- [RFC 8935, Push-Based Security Event Token (SET) Delivery Using HTTP](https://www.rfc-editor.org/rfc/rfc8935.html) (primary source; retrieved 2026-12-14). Error responses such as `invalid_request`.
- [RFC 8936, Poll-Based Security Event Token (SET) Delivery Using HTTP](https://www.rfc-editor.org/rfc/rfc8936.html) (primary source; retrieved 2026-12-14). `setErrs` in poll requests.
