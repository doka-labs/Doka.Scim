# Password verifiers

This reference describes how the EF store derives, configures and checks the
verifiers of User passwords.

## Default derivation

`AddScimResourceStore<TContext>()` installs the managed Bouncy Castle 2.7.0
Argon2id implementation. Assignment uses the configured policy, Unicode
preparation and a fresh random salt.

The default verifier uses Argon2id version 19, 19 MiB, two passes, one lane, a
16-byte salt and a 32-byte tag. One derivation may run at a time per host
service provider. Its slot stays occupied until the cryptographic call returns,
including when a request is cancelled.

The derivation runs before the write transaction starts, so it holds no database
lock. A create, PUT or PATCH first checks authorization, `If-Match` and the
password policy; a request refused there derives nothing. A repeated transaction
uses the verifier that is already derived.

The default policy refuses a password that is on the offline blocklist or equals
the `userName`. Comparing it with email addresses or service names needs an
`IScimPasswordContextGrant`. The blocklist is loaded with the first password
write.

A client that supplies credentials needs write access to the User schema's
`password` field.

## Host cryptography and rotation

`AddScimPasswordProcessing<HostArgon2id>()` on the same service collection
installs host-qualified cryptography. An `IScimPasswordPepper` supplies a
host-managed secret. Its `ResolveVersion` must resolve the exact recorded
context and key reference across rotations.

`ScimPasswordPepperKey` binds a key to the tenant and source of each password by
default. A host can pass a context of its own, for example one per tenant or per
installation. Every source under one context then shares the key: if it leaks or
is lost, the verifiers of all of them are affected. Without the exact recorded
key a verifier cannot be checked, so the key needs a backup of its own.

### Pepper keys

The host creates the key, stores it and computes the MAC in
`ScimPasswordPepperKey.ComputeMac`. The provider passes the message and never
sees the key. It therefore neither shortens nor pads a key, and it cannot check
its quality.

- **Origin.** Create each key with a cryptographically secure random generator.
  A long key or a well-formed key reference proves no quality.
- **Length.** Use 32 random bytes for a new key. A longer key from an equally
  good source is also possible.
- **Separation.** Two contexts are separate only when their key material
  differs. Two references to the same material give no separation. Create an
  independent key for each context, or derive each key with a qualified key
  derivation from the context.
- **Shared root.** Derived keys stay in one compromise domain. Whoever obtains
  the root key obtains every key derived from it.
- **Shared operation.** One vault or one administrator also couples independent
  keys. An outage or a compromise there affects all of them.
- **Storage.** Keep keys outside the database that holds the verifiers, for
  example in a key vault or a hardware module. A verifier stores only the
  context and the key reference.

`ScimPasswordProfile.HistoricalProfiles` keeps the authorized historical cost
profiles when host-specific parameters change. The built-in reader recognizes
the 19 MiB/t2/p1 and 64 MiB/t3/p4 profiles with 16-byte salts and 32-byte tags.

## Verification

Trusted host code can call `ScimCredentialProcessor.VerifyAsync` after obtaining
a verifier under current source, object and credential-comparison authority. It
checks the stored format and cost profile before allocating KDF work, then
compares the full derived tag in fixed time.

SCIM responses never contain the password. Searches do not compare passwords;
[Limitations](../limitations.md#dokascim) describes the answer to such a filter.
[SCIM User schema](https://www.rfc-editor.org/rfc/rfc7643.html#section-4.1.1),
[Argon2 version 1.3](https://www.rfc-editor.org/rfc/rfc9106.html)
