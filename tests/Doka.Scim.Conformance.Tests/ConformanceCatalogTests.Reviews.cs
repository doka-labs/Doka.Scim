namespace Doka.Scim.Conformance.Tests;

public sealed partial class ConformanceCatalogTests
{
    [Fact]
    public void Reviews_ApplicableStatements_CarryVerdictAndDate()
    {
        // Act
        var problems = s_documents
            .SelectMany(ConformanceReviews.Problems)
            .ToArray();

        // Assert
        Assert.Empty(problems);
    }

    [Fact]
    public void Reviews_ApplicableStatements_AreProven()
    {
        // Act
        var open = s_documents
            .SelectMany(ConformanceReviews.Unproven)
            .ToArray();

        // Assert
        Assert.Empty(open);
    }

    [Fact]
    public void Reviews_ApplicableStatements_JudgedTheCurrentContent()
    {
        // Arrange
        var sources = new TestSources(TestMethodInventory.Load());

        // Act
        var outdated = s_documents
            .SelectMany(document => ConformanceReviewDigest.Outdated(document, sources.Content))
            .ToArray();

        // Assert
        Assert.True(
            outdated.Length == 0,
            "Review these statements again, then record the date and this digest:\n" + string.Join('\n', outdated));
    }

    [Fact]
    public void Problems_ApplicableStatementsWithARecordedReview_ReportsNothing()
    {
        // Arrange
        var document = Document(
            8935,
            Statement("rfc8935-2-01", true, new ConformanceReview("2026-12-21", ConformanceReviews.Proven)),
            Statement("rfc8935-2-02", true, new ConformanceReview("2026-12-21", ConformanceReviews.NotProven)),
            Statement("rfc8935-2-03", false, null));

        // Act
        var problems = ConformanceReviews.Problems(document);

        // Assert
        Assert.Empty(problems);
    }

    [Theory]
    [InlineData(null, ConformanceReviews.Proven)]
    [InlineData("21.12.2026", ConformanceReviews.Proven)]
    [InlineData("2026-12-21", null)]
    [InlineData("2026-12-21", "covered")]
    [InlineData("2026-12-21", "Proven")]
    public void Problems_ApplicableStatementWithAnIncompleteReview_NamesTheStatement(
        string? date,
        string? verdict
    )
    {
        // Arrange
        var document = Document(8935, Statement("rfc8935-2-01", true, new ConformanceReview(date, verdict)));

        // Act
        var problems = ConformanceReviews.Problems(document);

        // Assert
        Assert.Equal("rfc8935-2-01", Assert.Single(problems));
    }

    [Fact]
    public void Problems_ApplicableStatementWithoutReview_NamesTheStatement()
    {
        // Arrange
        var document = Document(8935, Statement("rfc8935-2-01", true, null));

        // Act
        var problems = ConformanceReviews.Problems(document);

        // Assert
        Assert.Equal("rfc8935-2-01", Assert.Single(problems));
    }

    [Fact]
    public void Problems_NotApplicableStatementWithAReview_NamesTheStatement()
    {
        // Arrange
        var document = Document(
            8935,
            Statement("rfc8935-2-01", false, new ConformanceReview("2026-12-21", ConformanceReviews.Proven)));

        // Act
        var problems = ConformanceReviews.Problems(document);

        // Assert
        Assert.Equal("rfc8935-2-01", Assert.Single(problems));
    }

    [Fact]
    public void Unproven_Document_NamesTheNotProvenAndUnreviewedStatements()
    {
        // Arrange
        var document = Document(
            8936,
            Statement("rfc8936-2-01", true, new ConformanceReview("2026-12-21", ConformanceReviews.Proven)),
            Statement("rfc8936-2-02", true, new ConformanceReview("2026-12-21", ConformanceReviews.NotProven)),
            Statement("rfc8936-2-03", true, null),
            Statement("rfc8936-2-04", false, null));

        // Act
        var open = ConformanceReviews.Unproven(document);

        // Assert
        Assert.Equal(["rfc8936-2-02", "rfc8936-2-03"], open);
    }

    private static ConformanceDocument Document(
        int rfc,
        params ConformanceObligation[] obligations
    ) => new(
        "Title",
        $"https://www.rfc-editor.org/rfc/rfc{rfc}.txt",
        "digest",
        [
            new ConformanceSection(
                "2",
                "Section",
                $"https://www.rfc-editor.org/rfc/rfc{rfc}.html",
                [1, 2],
                "normative",
                obligations),
        ],
        rfc);

    private static ConformanceObligation Statement(
        string id,
        bool applies,
        ConformanceReview? review
    ) => new(
        id,
        [1, 2],
        "MUST",
        "recipient",
        "Statement.",
        applies,
        [],
        applies
            ? null
            : "Reason.",
        null,
        review);
}
