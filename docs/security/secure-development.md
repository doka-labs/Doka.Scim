# Secure development

## Review the boundary that changed

A change to a trust boundary of the [security
design](security-design.md#trust-boundaries) updates the threats, controls and
assurance cases there. It also updates the invariants in
[SECURITY.md](../../SECURITY.md) together with the code. The review checks that
the controls still hold; the [review
triggers](security-design.md#review-triggers) list the changes this applies to.
The ruleset `main` requires one approval and resolved threads for a pull
request; organization administrators can bypass it.

## Developer knowledge

The [contributing guide](../../CONTRIBUTING.md) names the rules for changes. The
[architecture decisions](../decisions/README.md) record the reasons behind each
contract. The [conformance documents](../conformance/README.md) show which
requirement of the RFCs each behavior fulfills. RFC 7644 section 7, RFC 7643
section 9 and RFC 9865 contain the security considerations of the protocol.

## Input validation

| Untrusted input | Where it is checked | Evidence |
| --- | --- | --- |
| Transport and credentials | before every endpoint ([ScimEndpointGuard.cs](../../src/Doka.AspNetCore.Scim/Hosting/ScimEndpointGuard.cs)) | `Send_PlainHttpToHostWithTransportSecurity_Returns403WithScimErrorBeforeAuthentication` in [ScimTransportSecurityTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimTransportSecurityTests.cs); `GetUsers_BasicCredentials_Returns401` in [ScimCallerCredentialsTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimCallerCredentialsTests.cs) |
| Request target and body size | while the request is read ([limits](../reference/request-limits.md)) | `Send_TargetOneByteOverTheDefaultLimit_Returns414NoStoreScimErrorWithoutEffect` in [ScimRequestTargetLimitTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimRequestTargetLimitTests.cs); `Send_BodyOneByteOverTheDefaultLimit_Returns413WithoutWriting` in [ScimBodyLimitTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Hosting/ScimBodyLimitTests.cs) |
| Bulk requests | operation count and decompressed size before any operation runs | `PostBulk_OneOperationOverThePublishedCount_Returns413WithoutWriting` in [ScimBulkJourneyTests.Limits.cs](../../tests/Doka.AspNetCore.Scim.Tests/Bulk/ScimBulkJourneyTests.Limits.cs); `PostBulk_SmallGzipBodyOverTheDecodedLimit_Returns413NamingTheLimit` in [ScimBulkJourneyTests.Limits.cs](../../tests/Doka.AspNetCore.Scim.Tests/Bulk/ScimBulkJourneyTests.Limits.cs) |
| Filters and PATCH paths | parsed against the SCIM grammar within `ScimFilterLimits` ([ScimFilterLimits.cs](../../src/Doka.Scim.Protocol/Filters/ScimFilterLimits.cs)) | `TryParse_NestingBeyondTheDepthLimit_ReturnsDepthLimit` in [ScimFilterParserTests.cs](../../tests/Doka.Scim.Protocol.Tests/Filters/ScimFilterParserTests.cs) |
| Fields of a write | compared with the grants of the channel and the host | `ExecuteAsync_HostWideningAFieldTheChannelCannotWrite_StillRejectsItsChangeWith403` in [ScimChannelOperationSpecification.Fields.cs](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Channels/ScimChannelOperationSpecification.Fields.cs) |
| User names and text | prepared by PRECIS and Unicode rules ([D-031](../decisions/D-031-compare-strings-by-unicode-rules-and-user-names-by-precis.md)) | `GetComparisonKey_InvalidFullName_ThrowsWithoutEchoingInput` in [ScimUserNamePreparationTests.cs](../../tests/Doka.Scim.Tests/Precis/ScimUserNamePreparationTests.cs); `GetKey_UnpairedSurrogate_ThrowsArgumentException` in [ScimStringComparisonTests.cs](../../tests/Doka.Scim.Tests/Collation/ScimStringComparisonTests.cs) |
| Pagination cursors | unsealed and compared with caller and search ([ScimSearchCursors.cs](../../src/Doka.Scim.Protocol/Search/ScimSearchCursors.cs)) | `ReadAsync_TamperedToken_RejectsTheCursorAsInvalid` in [ScimSearchCursorTests.cs](../../tests/Doka.AspNetCore.Scim.Tests/Search/ScimSearchCursorTests.cs) |
| Security event tokens | verified as a whole before a receipt is stored ([ScimSetCodec.Verification.cs](../../src/Doka.Scim.Protocol/Async/ScimSetCodec.Verification.cs)) | `VerifyAsync_AnotherVerificationKey_RejectsWithInvalidKey` in [ScimSetNumericDateTests.cs](../../tests/Doka.Scim.Protocol.Tests/Events/ScimSetNumericDateTests.cs); `VerifyAsync_UnknownEventBesideAKnownEvent_RejectsWithBadRequest` in [ScimSetEnvelopeTests.cs](../../tests/Doka.Scim.Protocol.Tests/Events/ScimSetEnvelopeTests.cs) |
| Import files | strict UTF-8 and unique properties, then the grants of the file channel | `ReadJsonArray_InvalidUtf8AfterAnEscapeInAnIgnoredValue_ThrowsInvalidSyntax` in [ScimImportUnicodeTests.cs](../../tests/Doka.Scim.Protocol.Tests/Imports/ScimImportUnicodeTests.cs); `ReadJsonArray_ObjectOrDuplicateProperty_ThrowsScimProtocolException` in [ScimFileChannelDefinitionTests.cs](../../tests/Doka.Scim.Protocol.Tests/Imports/ScimFileChannelDefinitionTests.cs); `RunAsync_ScopeWithoutTheGrantOfAMappedField_ReportsDeniedAndCreatesNothing` in [ScimFileChannelSpecification.cs](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Imports/ScimFileChannelSpecification.cs) |
| Host configuration | checked for contradictions at startup ([option values](../reference/startup-checks.md#option-values)) | the ranges in the [configuration reference](../reference/configuration.md) |

The checks describe what is valid, such as a grammar, a schema, a grant or a
range, and reject the rest. The offline blocklist for new passwords comes on top
of the length rule
([D-029](../decisions/D-029-check-new-passwords-against-length-and-an-offline-blocklist.md)).

## Hardening

| Mechanism | Where it is turned on |
| --- | --- |
| Nullable reference types, analyzers at `latest-Recommended`, code style in the build and warnings as errors | `Directory.Build.props` |
| Public API files, so that every change of the public API is visible | `Microsoft.CodeAnalysis.PublicApiAnalyzers` in `src/Directory.Build.props` |
| Package versions fixed by lock files, which CI must not change | `RestorePackagesWithLockFile` and `RestoreLockedMode` in `Directory.Build.props` |
| Packages only from nuget.org | `NuGet.config` |
| No `unsafe` code in the packages | no project sets `AllowUnsafeBlocks` |
| Transport and credential check on every endpoint | [assurance case](security-design.md#requests-are-secured-and-authenticated-first) |
| Request limits | [assurance case](security-design.md#request-work-is-bounded-by-default) |

The packages make no promise for trimming or native AOT.

## Static analysis and dependency review

| Check | Where it runs | What it blocks |
| --- | --- | --- |
| .NET analyzers, code style and public API files | every build, locally and in CI | a build with a warning or an undeclared change of the public API |
| Code style (`code-style.yml`) | `.github/workflows/ci.yml` | the required check `required / Required` |
| Workflow lint with actionlint, zizmor and shellcheck (`workflow-lint.yml`) | `.github/workflows/ci.yml` | the required check `required / Required` |
| Python checks with ruff and pyright (`eng/python-checks/run.sh`) | locally and in `.github/workflows/ci.yml` | the required check `required / Required` |
| CodeQL default setup for C# and GitHub Actions | GitHub code scanning on pull requests and weekly | a merge with an error or a high or critical security alert (ruleset `main`) |
| Dependency review (`dependency-review.yml`) | `.github/workflows/dependency-review.yml` on pull requests that are ready for review | the required check `dependency-review / Review` |
| NuGet audit of direct and transitive packages (`dependency-audit.yml`) | every night on `main`, on other active lines through `release-lines.yml` | nothing in regular builds, which only warn; the audit run fails |
| Dependabot for NuGet, the .NET SDK, GitHub Actions and container images | `.github/dependabot.yml` | nothing; each update is a pull request with the checks above |
| Actions pinned by full commit SHA | the Actions policy of the repository | a workflow that uses an action by tag |

CI skips the lint, style, Python and test jobs for a pull request that changes
only documentation. A draft skips CI and the dependency review until it is marked
ready for review.

## Dynamic analysis evidence

The tests run the provider behind a real Kestrel server. They use real servers
of MariaDB, MySQL, PostgreSQL and SQL Server, and SQLite files. [Test
ownership](../support-and-qualification.md#test-ownership) lists the projects.
Changed tokens, foreign keys, other tenants, oversized bodies and invalid
Unicode are part of them. `.github/workflows/conformance.yml` runs external SCIM
testers against three profiles of the reference host: `standard`, `extended` and
`entra`. A release publishes two HTML reports for each of the first two profiles
and one report of the expected deviations of all three. The reports of the
`entra` profile stay with the raw results of the run. The run fails when a check
does not pass and is not a known deviation; it is not a required check of a pull
request. No fuzzing runs.

## Cryptographic boundary

The provider implements no cipher, signature or hash of its own. It calls the
libraries below. For the AES-GCM profiles of security events it assembles the
encrypted token itself from their functions
([ScimSetGcm.cs](../../src/Doka.Scim.Protocol/Async/ScimSetGcm.cs)).

| Purpose | Algorithm | Library |
| --- | --- | --- |
| Password verifiers | Argon2id version 19 with 19 MiB, 2 passes, 1 lane | BouncyCastle.Cryptography ([D-014](../decisions/D-014-derive-argon2id-password-verifiers-with-bouncycastle.md)) |
| Salts, tokens and cursor references | random bytes | `RandomNumberGenerator` of .NET |
| Digests and keyed tags | SHA-2, HMAC-SHA-256 | .NET |
| Cursors, waiting requests, device secrets and the journal values of devices | the algorithms of the host's key ring | ASP.NET Core Data Protection |
| Signing and verifying security events | ES256 by default | Microsoft.IdentityModel.JsonWebTokens |
| Encrypting security events | RSA-OAEP-256 with A256CBC-HS512 by default; AES-GCM profiles use `AesGcm` of .NET | Microsoft.IdentityModel.JsonWebTokens and .NET |

The host is responsible for TLS certificates, the validation of client
credentials and the Data Protection key ring. It is also responsible for the
signing and encryption keys of security events, the optional password pepper and
the rotation of all of them. The provider only calls the pepper key through
`ScimPasswordPepperKey`, so the key can stay in a hardware module.

## Reports, advisories, and credentials

- Vulnerabilities are reported privately as the [security
  policy](../../SECURITY.md) describes; private vulnerability reporting is
  enabled for the repository.
- Secret scanning with push protection is enabled for the repository.
- The release obtains a short-lived nuget.org API key through Trusted Publishing
  in the publish job; the only stored secret is the nuget.org user name
  `NUGET_USER`.

## Primary sources

- [GitHub: About code scanning with
  CodeQL](https://docs.github.com/en/code-security/code-scanning/introduction-to-code-scanning/about-code-scanning-with-codeql)
- [GitHub: About dependency
  review](https://docs.github.com/en/code-security/supply-chain-security/understanding-your-software-supply-chain/about-dependency-review)
- [NuGet: Auditing package
  dependencies](https://learn.microsoft.com/nuget/concepts/auditing-packages)
- [GitHub: About secret
  scanning](https://docs.github.com/en/code-security/secret-scanning/introduction/about-secret-scanning)
- [NuGet: Trusted
  Publishing](https://learn.microsoft.com/nuget/nuget-org/trusted-publishing)
- [RFC 7644 section 7: Security
  considerations](https://www.rfc-editor.org/rfc/rfc7644.html#section-7)
