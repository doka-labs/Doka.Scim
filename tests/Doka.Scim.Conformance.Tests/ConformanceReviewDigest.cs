using System.Security.Cryptography;

namespace Doka.Scim.Conformance.Tests;

/// <summary>
/// Binds a proof review to the content it judged: the RFC text, the statement and the source of its named tests.
/// </summary>
internal static class ConformanceReviewDigest
{
    private const int DigestBytes = 8;

    /// <summary>Computes the digest of the content that a review of a statement judges.</summary>
    /// <param name="document">The catalog document of the statement.</param>
    /// <param name="obligation">The statement.</param>
    /// <param name="testContent">Returns the content of a named test.</param>
    /// <returns>The digest as 16 lowercase hexadecimal digits.</returns>
    internal static string Compute(
        ConformanceDocument document,
        ConformanceObligation obligation,
        Func<string, string> testContent
    )
    {
        string?[] statement =
        [
            document.Sha256,
            string.Join('-', obligation.Lines),
            obligation.Strength,
            obligation.Role,
            obligation.Statement,
            obligation.Note,
        ];

        var content = JsonSerializer.SerializeToUtf8Bytes(
            statement
                .Concat(
                    obligation
                        .Tests
                        .Order(StringComparer.Ordinal)
                        .SelectMany(test => new[] { test, testContent(test) }))
                .ToArray());

        return Convert.ToHexStringLower(
            SHA256
                .HashData(content)
                .AsSpan(0, DigestBytes));
    }

    /// <summary>
    /// Names each applicable statement whose review judged other content, or records no content, with the digest of
    /// the current content.
    /// </summary>
    internal static IEnumerable<string> Outdated(
        ConformanceDocument document,
        Func<string, string> testContent
    ) => document
        .Obligations
        .Where(obligation => obligation.Applies)
        .Select(obligation => (obligation.Id, obligation.Review?.Digest,
            Current: Compute(document, obligation, testContent)))
        .Where(review => review.Digest != review.Current)
        .Select(review => $"{review.Id} {review.Current}");
}
