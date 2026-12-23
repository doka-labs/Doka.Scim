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

A client that supplies credentials needs write access to the User schema's
`password` field.

## Host cryptography and rotation

`AddScimPasswordProcessing<HostArgon2id>()` on the same service collection
installs host-qualified cryptography. An `IScimPasswordPepper` supplies a
host-managed secret. Its `ResolveVersion` must resolve the exact recorded
context and key reference across rotations.

`ScimPasswordProfile.HistoricalProfiles` keeps the authorized historical cost
profiles when host-specific parameters change. The built-in reader recognizes
the 19 MiB/t2/p1 and 64 MiB/t3/p4 profiles with 16-byte salts and 32-byte tags.

## Verification

Trusted host code can call `ScimCredentialProcessor.VerifyAsync` after obtaining
a verifier under current source, object and credential-comparison authority. It
checks the stored format and cost profile before allocating KDF work, then
compares the full derived tag in fixed time.

SCIM response projection keeps the password write-only. Collection password
filters have a separate authorization and search-index qualification contract.
[SCIM User schema](https://www.rfc-editor.org/rfc/rfc7643.html#section-4.1.1),
[Argon2 version 1.3](https://www.rfc-editor.org/rfc/rfc9106.html)
