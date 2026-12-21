namespace Doka.Scim.Conformance.Tests;

/// <summary>
/// Judges the recorded proof reviews of the catalog statements: an applicable statement counts as covered only with
/// the verdict proven, and every other applicable statement is open.
/// </summary>
internal static class ConformanceReviews
{
    internal const string Proven = "proven";

    internal const string NotProven = "not-proven";

    internal static bool IsProven(
        ConformanceObligation obligation
    ) => obligation is { Applies: true, Review.Verdict: Proven };

    internal static bool IsOpen(
        ConformanceObligation obligation
    ) => obligation.Applies && !IsProven(obligation);

    /// <summary>
    /// Names the statements whose review is malformed: an applicable statement without a review, with a verdict
    /// other than proven or not-proven, or without a review date, and a not applicable statement with a review.
    /// </summary>
    internal static IEnumerable<string> Problems(
        ConformanceDocument document
    ) => document
        .Obligations
        .Where(obligation => obligation.Applies
            ? !IsRecorded(obligation.Review)
            : obligation.Review is not null)
        .Select(obligation => obligation.Id);

    /// <summary>Names the applicable statements of a document that are not proven.</summary>
    internal static IEnumerable<string> Unproven(
        ConformanceDocument document
    ) => document
        .Obligations
        .Where(IsOpen)
        .Select(obligation => obligation.Id);

    private static bool IsRecorded(
        ConformanceReview? review
    ) => review is { Verdict: Proven or NotProven, Date: { } date }
        && DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
}
