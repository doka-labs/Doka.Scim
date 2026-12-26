# draft-ietf-httpapi-idempotency-key-header-09: The Idempotency-Key HTTP Header Field (Internet-Draft, not an RFC)

Read the draft: <https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09>

Line numbers refer to <https://www.ietf.org/archive/id/draft-ietf-httpapi-idempotency-key-header-09.txt>.
SHA-256 of that text: `475394a0f46c04e544e1ec73816425ebb6148dfd82a87d3a6421fd789aadd643`.
Every section heading links to that section of the RFC.

## Contents

- [Header](#section-header)
- [Abstract](#section-abstract)
- [About This Document](#section-about-this-document)
- [Status of This Memo](#section-status-of-this-memo)
- [Copyright Notice](#section-copyright-notice)
- [Table of Contents](#section-table-of-contents)
- [1 Introduction](#section-1)
  - [1.1 Notational Conventions](#section-1-1)
- [2 The Idempotency-Key HTTP Request Header Field](#section-2)
  - [2.1 Syntax](#section-2-1)
  - [2.2 Uniqueness of Idempotency Key](#section-2-2)
  - [2.3 Idempotency Key Validity and Expiry](#section-2-3)
  - [2.4 Idempotency Fingerprint](#section-2-4)
  - [2.5 Responsibilities](#section-2-5)
    - [2.5.1 Client](#section-2-5-1)
    - [2.5.2 Resource](#section-2-5-2)
  - [2.6 Idempotency Enforcement](#section-2-6)
  - [2.7 Error Handling](#section-2-7)
- [3 IANA Considerations](#section-3)
  - [3.1 The Idempotency-Key HTTP Request Header Field](#section-3-1)
- [4 Implementation Status](#section-4)
  - [4.1 Implementing the Concept](#section-4-1)
- [5 Security Considerations](#section-5)
- [6 Examples](#section-6)
- [7 References](#section-7)
  - [7.1 Normative References](#section-7-1)
  - [7.2 Informative References](#section-7-2)
- [Appendix A Changes from Draft-08](#section-appendix-a)
- [Acknowledgments](#section-acknowledgments)
- [Authors' Addresses](#section-authors--addresses)

<a id="section-header"></a>

## [Header](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09)

Lines 1-14, informative.

- `draft-ietf-httpapi-idempotency-key-header-09-header-01` context, reader: Identifies the document, its authors, its category and its date.
  - Not applicable: Publication context without an obligation to execute.

<a id="section-abstract"></a>

## [Abstract](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#abstract)

Lines 16-19, informative.

- `draft-ietf-httpapi-idempotency-key-header-09-abstract-01` context, reader: Summarizes the document.
  - Not applicable: Context without an obligation to execute.

<a id="section-about-this-document"></a>

## [About This Document](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#name-about-this-document)

Lines 21-36, informative.

- `draft-ietf-httpapi-idempotency-key-header-09-about-this-document-01` context, reader: Points to the status, discussion list and source of the draft.
  - Not applicable: Editorial note without an obligation to execute.

<a id="section-status-of-this-memo"></a>

## [Status of This Memo](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#status-of-memo)

Lines 38-61, informative.

- `draft-ietf-httpapi-idempotency-key-header-09-status-of-this-memo-01` context, reader: States the publication status of the document.
  - Not applicable: Publication context without an obligation to execute.

<a id="section-copyright-notice"></a>

## [Copyright Notice](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#copyright)

Lines 63-75, legal.

- `draft-ietf-httpapi-idempotency-key-header-09-copyright-notice-01` context, reader: States the IETF Trust copyright terms and the license for extracted code components.
  - Not applicable: Legal notice without an obligation to execute.

<a id="section-table-of-contents"></a>

## [Table of Contents](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#toc)

Lines 77-114, informative.

- `draft-ietf-httpapi-idempotency-key-header-09-table-of-contents-01` context, reader: Lists the document structure.
  - Not applicable: Document structure without an obligation to execute.

<a id="section-1"></a>

## [1 Introduction](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#section-1)

Lines 117-138, informative.

- `draft-ietf-httpapi-idempotency-key-header-09-1-01` context, reader: Explains idempotency and why a client cannot safely retry a POST that timed out.
  - Not applicable: Introduction without an obligation to execute.

<a id="section-1-1"></a>

## [1.1 Notational Conventions](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#section-1.1)

Lines 140-149, normative.

- `draft-ietf-httpapi-idempotency-key-header-09-1.1-01` context, reader: Defines the requirements keywords and the term resource.
  - Not applicable: Notational convention without an obligation to execute.

<a id="section-2"></a>

## [2 The Idempotency-Key HTTP Request Header Field](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#section-2)

Lines 151-156, informative.

- `draft-ietf-httpapi-idempotency-key-header-09-2-01` descriptive, provider: An idempotency key is a unique value the client generates and the resource uses to recognize retries of the same request; the Idempotency-Key request header field carries it.
  - Proven, reviewed 2026-12-21.
  - [`ScimRestEndpointTests.Post_NewKeyWithAnIdempotencyKey_CreatesTheUser`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Idempotency.cs)
  - [`ScimRestEndpointTests.Post_RetryWithTheSameKeyAndBody_ReplaysTheAnswerWithoutASecondUser`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Idempotency.cs)

<a id="section-2-1"></a>

## [2.1 Syntax](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#section-2.1)

Lines 158-170, normative.

- `draft-ietf-httpapi-idempotency-key-header-09-2.1-01` MUST, client/provider: Idempotency-Key is an Item Structured Header Field whose value is a String.
  - Provider behavior: A field that is no String is refused with 400 as malformed, the same status a POST without the field receives (RFC 9651 section 4.2).
  - Proven, reviewed 2026-12-24.
  - [`ScimRestConfigurationTests.Parse_StructuredFieldString_ReturnsTheUnescapedKey`](../../tests/Doka.Scim.Protocol.Tests/Rest/ScimRestConfigurationTests.cs)
  - [`ScimRestConfigurationTests.Parse_ItemThatIsNoString_Throws400Malformed`](../../tests/Doka.Scim.Protocol.Tests/Rest/ScimRestConfigurationTests.cs)
  - [`ScimRestConfigurationTests.Parse_FieldThatIsNoValidStructuredFieldItem_Throws400Malformed`](../../tests/Doka.Scim.Protocol.Tests/Rest/ScimRestConfigurationTests.cs)
  - [`ScimRestEndpointTests.Post_IdempotencyKeyThatIsNoStructuredString_Returns400ProblemAndCreatesNothing`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Idempotency.cs)

<a id="section-2-2"></a>

## [2.2 Uniqueness of Idempotency Key](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#section-2.2)

Lines 173-198, normative.

- `draft-ietf-httpapi-idempotency-key-header-09-2.2-01` MUST, client/provider: The idempotency key is unique and is not reused with another request that has a different payload.
  - Provider behavior: The client keeps its keys unique; the channel detects reuse through the fingerprint and answers 422 (section 2.7).
  - Proven, reviewed 2026-12-21.
  - [`ScimRestEndpointTests.Post_SameKeyWithADifferentBody_Returns422ProblemAndKeepsTheFirstUser`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Idempotency.cs)
  - [`ScimRestEndpointTests.Post_SameKeyForAnotherRecordKey_Returns422AndCreatesNothing`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Rules.cs)
  - [`ScimRestOperationSpecification.ExecuteAsync_PostReusingTheIdempotencyKeyForAnotherBody_Answers422`](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Store/ScimRestOperationSpecification.cs) (every database adapter)
- `draft-ietf-httpapi-idempotency-key-header-09-2.2-02` MAY, provider: An idempotency key is opaque; a resource may define what makes a key unique, and otherwise two keys are the same only if their values match exactly.
  - Provider behavior: A key belongs to the tenant, source and client of the caller and to the channel prefix; within that scope, two keys are the same only if their values match exactly.
  - Proven, reviewed 2026-12-24.
  - [`ScimRestEndpointTests.Post_KeyThatDiffersOnlyInCase_IsAnotherKey`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Rules.cs)
  - [`ScimRestEndpointTests.Post_SameKeyFromAnotherClient_IsAnotherKey`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Rules.cs)
  - [`ScimRestProblemTests.Guide_IdempotencyPolicy_PublishesTheKeyFormatExpiryAndFingerprint`](../../tests/Doka.Scim.Protocol.Tests/Rest/ScimRestProblemTests.cs)
- `draft-ietf-httpapi-idempotency-key-header-09-2.2-03` context, reader: Shows a key that combines a tenant identifier with a request number.
  - Not applicable: Example without an obligation to execute.
- `draft-ietf-httpapi-idempotency-key-header-09-2.2-04` SHOULD, client: A UUID or a similar random identifier is recommended as an idempotency key.
  - Not applicable: Client duty; the channel accepts any String of 1 to 255 characters.

<a id="section-2-3"></a>

## [2.3 Idempotency Key Validity and Expiry](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#section-2.3)

Lines 200-204, normative.

- `draft-ietf-httpapi-idempotency-key-header-09-2.3-01` SHOULD, provider: A resource may require time-based keys so that it can purge a key upon expiry; it defines its expiration policy and publishes it in its documentation.
  - Proven, reviewed 2026-12-24.
  - [`ScimRestOperationSpecification.ReserveAsync_KeyPastItsExpiry_ReservesItAgain`](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Store/ScimRestOperationSpecification.cs) (every database adapter)
  - [`ScimRestOperationSpecification.ReserveAsync_KeyBeforeItsExpiry_ReturnsTheHolderWithoutAnAnswer`](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Store/ScimRestOperationSpecification.cs) (every database adapter)
  - [`ScimRestConfigurationTests.Channel_RetentionOfZero_Throws`](../../tests/Doka.Scim.Protocol.Tests/Rest/ScimRestConfigurationTests.cs)
  - [`ScimRestProblemTests.Guide_IdempotencyPolicy_PublishesTheKeyFormatExpiryAndFingerprint`](../../tests/Doka.Scim.Protocol.Tests/Rest/ScimRestProblemTests.cs)
  - [`ScimRestEndpointTests.Post_KeyJustBeforeItsExpiry_IsStillRefusedForAnotherRequest`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Receipts.cs)
  - [`ScimRestEndpointTests.Post_KeyAtItsExpiry_CountsAsUnseenAndCreatesTheUser`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Receipts.cs)

<a id="section-2-4"></a>

## [2.4 Idempotency Fingerprint](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#section-2.4)

Lines 206-252, normative.

- `draft-ietf-httpapi-idempotency-key-header-09-2.4-01` SHOULD, provider: A resource may store a fingerprint of the request payload with the key to detect a key reused with a different request; a resource that does so documents it.
  - Proven, reviewed 2026-12-24.
  - [`ScimRestEndpointTests.Post_SameKeyWithADifferentBody_Returns422ProblemAndKeepsTheFirstUser`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Idempotency.cs)
  - [`ScimRestProblemTests.Guide_IdempotencyPolicy_PublishesTheKeyFormatExpiryAndFingerprint`](../../tests/Doka.Scim.Protocol.Tests/Rest/ScimRestProblemTests.cs)
- `draft-ietf-httpapi-idempotency-key-header-09-2.4-02` descriptive, provider: For a key seen before, a matching fingerprint makes the request a duplicate handled under section 2.6, and a fingerprint that does not match fails the request under section 2.7 without returning the result of the original request.
  - Proven, reviewed 2026-12-21.
  - [`ScimRestEndpointTests.Post_RetryWithTheSameKeyAndBody_ReplaysTheAnswerWithoutASecondUser`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Idempotency.cs)
  - [`ScimRestEndpointTests.Post_SameKeyWithADifferentBody_Returns422ProblemAndKeepsTheFirstUser`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Idempotency.cs)
  - [`ScimRestEndpointTests.Post_SameKeyForAnotherRecordKey_Returns422AndCreatesNothing`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Rules.cs)
- `draft-ietf-httpapi-idempotency-key-header-09-2.4-03` descriptive, provider: A resource without fingerprints handles a key reused with a different payload as a duplicate.
  - Not applicable: The channel uses fingerprints.
- `draft-ietf-httpapi-idempotency-key-header-09-2.4-04` descriptive, provider: Requests with different idempotency keys are distinct requests and are each processed, even if their fingerprints match.
  - Proven, reviewed 2026-12-21.
  - [`ScimRestEndpointTests.Post_SameBodyWithAnotherKey_RunsTheRequestAgain`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Rules.cs)
- `draft-ietf-httpapi-idempotency-key-header-09-2.4-05` descriptive, provider: The resource decides how it computes the fingerprint; requests that differ only outside the part the fingerprint covers count as the same request.
  - Provider behavior: The fingerprint covers the request method, the resource type, the key of the route and the whole body.
  - Proven, reviewed 2026-12-24.
  - [`ScimRestEndpointTests.Post_SameKeyForAnotherRecordKey_Returns422AndCreatesNothing`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Rules.cs)
  - [`ScimRestProblemTests.Guide_IdempotencyPolicy_PublishesTheKeyFormatExpiryAndFingerprint`](../../tests/Doka.Scim.Protocol.Tests/Rest/ScimRestProblemTests.cs)

<a id="section-2-5"></a>

## [2.5 Responsibilities](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#section-2.5)

Lines 254-254, informative.

This section states nothing to prove.

<a id="section-2-5-1"></a>

## [2.5.1 Client](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#section-2.5.1)

Lines 256-270, normative.

- `draft-ietf-httpapi-idempotency-key-header-09-2.5.1-01` SHOULD, client: Clients understand the published idempotency requirements, generate keys accordingly and send a unique key with each request; a client may send the field to state that the action is to be performed once.
  - Not applicable: Client duty without an obligation for the provider.

<a id="section-2-5-2"></a>

## [2.5.2 Resource](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#section-2.5.2)

Lines 272-292, normative.

- `draft-ietf-httpapi-idempotency-key-header-09-2.5.2-01` SHOULD, provider: A resource documents its idempotency-related behavior, including any expiration policy, and manages the lifecycle of the key.
  - Proven, reviewed 2026-12-24.
  - [`ScimRestProblemTests.Guide_IdempotencyPolicy_PublishesTheKeyFormatExpiryAndFingerprint`](../../tests/Doka.Scim.Protocol.Tests/Rest/ScimRestProblemTests.cs)
  - [`ScimRestProblemTests.Guide_IdempotencyProblem_DocumentsItsTypeTitleAndStatus`](../../tests/Doka.Scim.Protocol.Tests/Rest/ScimRestProblemTests.cs)
  - [`ScimRestOperationSpecification.ReserveAsync_KeyPastItsExpiry_ReservesItAgain`](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Store/ScimRestOperationSpecification.cs) (every database adapter)
  - [`ScimRestEndpointTests.Post_KeyJustBeforeItsExpiry_IsStillRefusedForAnotherRequest`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Receipts.cs)
  - [`ScimRestEndpointTests.Post_KeyAtItsExpiry_CountsAsUnseenAndCreatesTheUser`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Receipts.cs)
- `draft-ietf-httpapi-idempotency-key-header-09-2.5.2-02` SHOULD, provider: For each request, the server identifies the key from the Idempotency-Key request header field, generates the fingerprint if required and enforces idempotency.
  - Proven, reviewed 2026-12-21.
  - [`ScimRestEndpointTests.Post_RetryWithTheSameKeyAndBody_ReplaysTheAnswerWithoutASecondUser`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Idempotency.cs)
  - [`ScimRestEndpointTests.Post_SameKeyWithADifferentBody_Returns422ProblemAndKeepsTheFirstUser`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Idempotency.cs)
  - [`ScimRestEndpointTests.Post_WithoutAnIdempotencyKey_Returns400ProblemAndCreatesNothing`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Idempotency.cs)

<a id="section-2-6"></a>

## [2.6 Idempotency Enforcement](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#section-2.6)

Lines 294-314, normative.

- `draft-ietf-httpapi-idempotency-key-header-09-2.6-01` SHOULD, provider: A first request, whose key and fingerprint have not been seen, is processed normally and answered with an appropriate response and status code.
  - Proven, reviewed 2026-12-24.
  - [`ScimRestEndpointTests.Post_NewKeyWithAnIdempotencyKey_CreatesTheUser`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Idempotency.cs)
  - [`ScimRestEndpointTests.Post_KeyOfAnExistingUser_Returns409AndKeepsTheUser`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Idempotency.cs)
- `draft-ietf-httpapi-idempotency-key-header-09-2.6-02` SHOULD, provider: A retry after the original request completed receives a response consistent with the request being completed according to the user's intent.
  - Provider behavior: An answer of 408, 409, 412, 429 or 5xx before the creation committed is not stored and releases the key, so a retry runs the request again; after the commit the key stays held, and a retry receives 201 even when the first answer failed. A caller that lost the grant to create receives 404.
  - Proven, reviewed 2026-12-25.
  - [`ScimRestEndpointTests.Post_RetryWithTheSameKeyAndBody_ReplaysTheAnswerWithoutASecondUser`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Idempotency.cs)
  - [`ScimRestEndpointTests.Post_Retry_ReplaysTheEntityTagOfTheCreatedUser`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Conditions.cs)
  - [`ScimRestOperationSpecification.ExecuteAsync_PostRetriedWithTheSameIdempotencyKey_ReplaysTheStatusWithTheRecord`](../../tests/Doka.EntityFrameworkCore.Scim.Specification/Cases/Store/ScimRestOperationSpecification.cs) (every database adapter)
  - [`ScimRestEndpointTests.Post_FirstAttemptAnsweredWith503_RunsTheRetryAgain`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Conditions.cs)
  - [`ScimRestEndpointTests.Post_FirstAttemptFailedWithAnUnexpectedException_RunsTheRetryAgain`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Conditions.cs)
  - [`ScimRestEndpointTests.Post_RetryAfterA412WithoutTheFailedCondition_RunsAgainAndCreatesTheUser`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Idempotency.cs)
  - [`ScimRestEndpointTests.Post_RetryAfterAConflictAnswer_RunsTheRequestAgain`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Idempotency.cs)
  - [`ScimRestEndpointTests.Post_RetryAfterTheCreateGrantWasRevoked_Returns404InsteadOfTheStoredAnswer`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Formats.cs)
  - [`ScimRestEndpointTests.Post_GroupWhoseAnswerFailedAfterTheCreation_AnswersTheRetryAsCreated`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Committed.cs)
  - [`ScimRestEndpointTests.Post_GroupWhoseAnswerFailedAfterTheCreation_RefusesTheKeyForAnotherBody`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Committed.cs)
  - [`ScimRestEndpointTests.Post_ClientThatLeavesAfterTheCommit_ReceivesTheCreationOnItsRetry`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Receipts.cs)
- `draft-ietf-httpapi-idempotency-key-header-09-2.6-03` SHOULD, provider: A retry before the original request completed receives a resource conflict error.
  - Proven, reviewed 2026-12-21.
  - [`ScimRestEndpointTests.Post_RetryWhileTheFirstRequestRuns_Returns409Outstanding`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Idempotency.cs)

<a id="section-2-7"></a>

## [2.7 Error Handling](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#section-2.7)

Lines 316-409, normative.

- `draft-ietf-httpapi-idempotency-key-header-09-2.7-01` SHOULD, provider: A request without the Idempotency-Key header field for a documented operation that requires it is answered with 400 and a body containing a link to the relevant documentation.
  - Proven, reviewed 2026-12-24.
  - [`ScimRestEndpointTests.Post_WithoutAnIdempotencyKey_Returns400ProblemAndCreatesNothing`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Idempotency.cs)
  - [`ScimRestProblemTests.Type_IdempotencyProblem_ResolvesToAHeadingOfTheGuide`](../../tests/Doka.Scim.Protocol.Tests/Rest/ScimRestProblemTests.cs)
- `draft-ietf-httpapi-idempotency-key-header-09-2.7-02` context, reader: Shows a 400 problem detail and a Link header that points to the documentation.
  - Not applicable: Example without an obligation to execute.
- `draft-ietf-httpapi-idempotency-key-header-09-2.7-03` SHOULD, provider: An attempt to reuse a key with a different request payload is answered with 422 and a body containing a link to the relevant documentation.
  - Proven, reviewed 2026-12-24.
  - [`ScimRestEndpointTests.Post_SameKeyWithADifferentBody_Returns422ProblemAndKeepsTheFirstUser`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Idempotency.cs)
  - [`ScimRestProblemTests.Type_IdempotencyProblem_ResolvesToAHeadingOfTheGuide`](../../tests/Doka.Scim.Protocol.Tests/Rest/ScimRestProblemTests.cs)
- `draft-ietf-httpapi-idempotency-key-header-09-2.7-04` context, reader: Shows a 422 problem detail and a Link header that points to the documentation.
  - Not applicable: Example without an obligation to execute.
- `draft-ietf-httpapi-idempotency-key-header-09-2.7-05` SHOULD, provider: A retry while the original request is still processed is answered with 409 and a body containing a problem description.
  - Proven, reviewed 2026-12-21.
  - [`ScimRestEndpointTests.Post_RetryWhileTheFirstRequestRuns_Returns409Outstanding`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Idempotency.cs)
- `draft-ietf-httpapi-idempotency-key-header-09-2.7-06` context, reader: Shows a 409 problem detail and a Link header alternative.
  - Not applicable: Example without an obligation to execute.
- `draft-ietf-httpapi-idempotency-key-header-09-2.7-07` MUST, client/provider: Clients correct a failed request before retrying it, except after 409; a retry that is not corrected fails again with one of the errors above.
  - Proven, reviewed 2026-12-21.
  - [`ScimRestEndpointTests.Post_SameKeyWithADifferentBodyRetried_Returns422Again`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Rules.cs)
  - [`ScimRestEndpointTests.Post_WithoutAnIdempotencyKey_Returns400ProblemAndCreatesNothing`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Idempotency.cs)
- `draft-ietf-httpapi-idempotency-key-header-09-2.7-08` SHOULD, client: For other 4xx and 5xx errors, the client acts as the documentation of the resource says.
  - Not applicable: Client duty without an obligation for the provider.

<a id="section-3"></a>

## [3 IANA Considerations](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#section-3)

Lines 411-411, registry.

This section states nothing to prove.

<a id="section-3-1"></a>

## [3.1 The Idempotency-Key HTTP Request Header Field](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#section-3.1)

Lines 413-422, informative.

- `draft-ietf-httpapi-idempotency-key-header-09-3.1-01` context, reader: Registers the Idempotency-Key field name.
  - Not applicable: Registration context without an obligation to execute.

<a id="section-4"></a>

## [4 Implementation Status](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#section-4)

Lines 424-527, informative.

- `draft-ietf-httpapi-idempotency-key-header-09-4-01` context, reader: Lists known implementations of the header field.
  - Not applicable: Implementation status note, removed on publication, without an obligation to execute.

<a id="section-4-1"></a>

## [4.1 Implementing the Concept](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#section-4.1)

Lines 529-627, informative.

- `draft-ietf-httpapi-idempotency-key-header-09-4.1-01` context, reader: Lists implementations of the concept with other mechanisms.
  - Not applicable: Implementation status note, removed on publication, without an obligation to execute.

<a id="section-5"></a>

## [5 Security Considerations](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#section-5)

Lines 629-662, normative.

- `draft-ietf-httpapi-idempotency-key-header-09-5-01` descriptive, reader: Describes injection attacks and data leaks against resources with weak or unvalidated keys.
  - Not applicable: Threat description without an obligation to execute.
- `draft-ietf-httpapi-idempotency-key-header-09-5-02` descriptive, provider: The resource establishes and publishes a fixed key format, validates every key against it before processing the request, and looks keys up by a composite of the client's key and client-specific attributes known only to the resource.
  - Proven, reviewed 2026-12-24.
  - [`ScimRestProblemTests.Guide_IdempotencyPolicy_PublishesTheKeyFormatExpiryAndFingerprint`](../../tests/Doka.Scim.Protocol.Tests/Rest/ScimRestProblemTests.cs)
  - [`ScimRestEndpointTests.Post_IdempotencyKeyThatIsNoStructuredString_Returns400ProblemAndCreatesNothing`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Idempotency.cs)
  - [`ScimRestEndpointTests.Post_EmptyIdempotencyKey_Returns400UnacceptableProblemAndCreatesNothing`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Idempotency.cs)
  - [`ScimRestConfigurationTests.Parse_KeyLongerThan255Characters_Throws400Unacceptable`](../../tests/Doka.Scim.Protocol.Tests/Rest/ScimRestConfigurationTests.cs)
  - [`ScimRestEndpointTests.Post_SameKeyFromAnotherClient_IsAnotherKey`](../../tests/Doka.AspNetCore.Scim.Tests/Rest/ScimRestEndpointTests.Rules.cs)

<a id="section-6"></a>

## [6 Examples](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#section-6)

Lines 664-682, example.

- `draft-ietf-httpapi-idempotency-key-header-09-6-01` context, reader: Shows keys generated as a UUID and by a random string generator.
  - Not applicable: Example without an obligation to execute.

<a id="section-7"></a>

## [7 References](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#section-7)

Lines 684-684, references.

- `draft-ietf-httpapi-idempotency-key-header-09-7-01` context, reader: Lists the referenced documents.
  - Not applicable: Bibliographic context without an obligation to execute.

<a id="section-7-1"></a>

## [7.1 Normative References](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#section-7.1)

Lines 686-712, references.

- `draft-ietf-httpapi-idempotency-key-header-09-7.1-01` context, reader: Lists the referenced documents.
  - Not applicable: Bibliographic context without an obligation to execute.

<a id="section-7-2"></a>

## [7.2 Informative References](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#section-7.2)

Lines 714-719, references.

- `draft-ietf-httpapi-idempotency-key-header-09-7.2-01` context, reader: Lists the referenced documents.
  - Not applicable: Bibliographic context without an obligation to execute.

<a id="section-appendix-a"></a>

## [Appendix A Changes from Draft-08](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#appendix-A)

Lines 721-739, informative.

- `draft-ietf-httpapi-idempotency-key-header-09-appendix-a-01` context, reader: Lists the changes from draft 08.
  - Not applicable: Change log without an obligation to execute.

<a id="section-acknowledgments"></a>

## [Acknowledgments](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#name-acknowledgments)

Lines 741-752, informative.

- `draft-ietf-httpapi-idempotency-key-header-09-acknowledgments-01` context, reader: Thanks the contributors.
  - Not applicable: Editorial back matter without an obligation to execute.

<a id="section-authors--addresses"></a>

## [Authors' Addresses](https://datatracker.ietf.org/doc/html/draft-ietf-httpapi-idempotency-key-header-09#authors-addresses)

Lines 754-784, informative.

- `draft-ietf-httpapi-idempotency-key-header-09-authors-addresses-01` context, reader: Lists the addresses of the authors.
  - Not applicable: Editorial back matter without an obligation to execute.
