namespace Doka.Scim.Conformance.Tests;

public sealed class ConformanceReviewDigestTests
{
    private const string Source = """
        namespace Example;

        public sealed class SampleTests
        {
            public static TheoryData<string> Names => ["first", "second"];

            [Theory]
            [InlineData("a, b", 1)]
            public void Send_Name_IsStored(string name, int count)
            {
                // Assert
                Assert.Equal($"{(count > 0 ? "a, b" : "}")}", name);
            }

            [Theory]
            [MemberData(nameof(Names))]
            public async Task Read_Name_IsReturned(string name) => await ReadAsync(name, new() { Value = 1 });

            private static Task ReadAsync(string name, Options options) => Task.CompletedTask;
        }
        """;

    [Fact]
    public void Outdated_ReviewOfTheCurrentContent_NamesNothing()
    {
        // Arrange
        var reviewed = Reviewed("The provider returns the name.", Source);

        // Act
        var outdated = ConformanceReviewDigest.Outdated(reviewed, Content(Source));

        // Assert
        Assert.Empty(outdated);
    }

    [Fact]
    public void Outdated_StatementChangedAfterTheReview_NamesTheStatement()
    {
        // Arrange
        var reviewed = Reviewed("The provider returns the name.", Source);
        var obligation = Assert.Single(reviewed.Obligations);
        var changed = Document(obligation with { Statement = "The provider MUST return the name." });

        // Act
        var outdated = ConformanceReviewDigest.Outdated(changed, Content(Source));

        // Assert
        Assert.StartsWith("rfc8935-2-01 ", Assert.Single(outdated), StringComparison.Ordinal);
    }

    [Fact]
    public void Outdated_ReviewWithoutADigest_NamesTheStatement()
    {
        // Arrange
        var document = Document(
            Obligation("Statement.") with { Review = new ConformanceReview("2026-12-21", "proven") });

        // Act
        var outdated = ConformanceReviewDigest.Outdated(document, Content(Source));

        // Assert
        Assert.StartsWith("rfc8935-2-01 ", Assert.Single(outdated), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("[InlineData(\"a, b\", 1)]", "[InlineData(\"a,b\", 1)]")]
    [InlineData("count > 0", "count > 1")]
    [InlineData("\"second\"", "\"third\"")]
    [InlineData("Value = 1", "Value = 2")]
    public void Outdated_NamedTestChangedAfterTheReview_NamesTheStatement(
        string before,
        string after
    )
    {
        // Arrange
        var reviewed = Reviewed("The provider returns the name.", Source);
        var changed = Source.Replace(before, after, StringComparison.Ordinal);

        // Act
        var outdated = ConformanceReviewDigest.Outdated(reviewed, Content(changed));

        // Assert
        Assert.StartsWith("rfc8935-2-01 ", Assert.Single(outdated), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("(string name, int count)", "(\n        string name,\n        int count\n    )")]
    [InlineData("// Assert", "// Assert that the name is unchanged")]
    [InlineData("\"second\"];", "\"second\",\n    ];")]
    [InlineData("Task.CompletedTask", "Task.FromResult(name)")]
    public void Outdated_OnlyFormattingOrAnotherMemberChanged_NamesNothing(
        string before,
        string after
    )
    {
        // Arrange
        var reviewed = Reviewed("The provider returns the name.", Source);
        var changed = Source.Replace(before, after, StringComparison.Ordinal);

        // Act
        var outdated = ConformanceReviewDigest.Outdated(reviewed, Content(changed));

        // Assert
        Assert.NotEqual(Source, changed);
        Assert.Empty(outdated);
    }

    [Fact]
    public void Tokenize_RawLiteralInAnotherIndentation_ReturnsTheSameTokens()
    {
        // Arrange
        const string shallow = "var text = \"\"\"\n    {\n      \"a\": 1\n    }\n    \"\"\";";
        const string deep = "var text =\n    \"\"\"\n        {\n          \"a\": 1\n        }\n        \"\"\";";

        // Act
        var tokens = SourceTokenizer.Tokenize(deep);

        // Assert
        Assert.Equal(SourceTokenizer.Tokenize(shallow), tokens);
    }

    [Fact]
    public void Content_UnknownTest_ThrowsInvalidDataException()
    {
        // Act
        var exception = Record.Exception(() => Content(Source)("Example.SampleTests.Send_Other_IsStored"));

        // Assert
        Assert.IsType<InvalidDataException>(exception);
    }

    private static Func<string, string> Content(
        string source
    ) => test => TestSources.Content(
        SourceMembers.Read(source),
        "SampleTests",
        test
            .Split('.')[^1],
        _ => []);

    private static ConformanceDocument Reviewed(
        string statement,
        string source
    )
    {
        var obligation = Obligation(statement);
        var digest = ConformanceReviewDigest.Compute(Document(obligation), obligation, Content(source));

        return Document(obligation with { Review = new ConformanceReview("2026-12-21", "proven", digest) });
    }

    private static ConformanceDocument Document(
        ConformanceObligation obligation
    ) => new(
        "Title",
        "https://www.rfc-editor.org/rfc/rfc8935.txt",
        "digest",
        [
            new ConformanceSection(
                "2",
                "Section",
                "https://www.rfc-editor.org/rfc/rfc8935.html",
                [1, 2],
                "normative",
                [obligation]),
        ],
        8935);

    private static ConformanceObligation Obligation(
        string statement
    ) => new(
        "rfc8935-2-01",
        [1, 2],
        "MUST",
        "recipient",
        statement,
        true,
        ["Example.SampleTests.Send_Name_IsStored", "Example.SampleTests.Read_Name_IsReturned"]);
}
