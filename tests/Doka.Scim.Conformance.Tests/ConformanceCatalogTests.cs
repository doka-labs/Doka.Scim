using System.Text.RegularExpressions;

namespace Doka.Scim.Conformance.Tests;

public sealed partial class ConformanceCatalogTests
{
    private static readonly IReadOnlyList<ConformanceDocument> s_documents = ConformanceCatalog.Load();

    [Fact]
    public void Load_CommittedCatalog_CoversTheBindingStandards()
    {
        // Act
        var rfcs = s_documents
            .Select(document => document.FileName)
            .ToArray();

        // Assert
        Assert.Equal(
            [
                "rfc5789", "rfc7396", "rfc7642", "rfc7643", "rfc7644", "rfc8935", "rfc8936", "rfc9110", "rfc9457",
                "rfc9651", "rfc9865", "rfc9944", "rfc9967", "draft-ietf-httpapi-idempotency-key-header-09",
            ],
            rfcs);
    }

    [Fact]
    public void Load_Documents_NameEitherAnRfcOrAVersionedDraft()
    {
        // Act
        var problems = s_documents
            .Where(document => document.Rfc is null == document.Draft is null
                || (document.Draft is { } draft
                    && !DraftPattern()
                        .IsMatch(draft)))
            .Select(document => document.Title)
            .ToArray();

        // Assert
        Assert.Empty(problems);
    }

    [Fact]
    public void Load_Statements_HaveUniqueWellFormedIdsWithinTheirSection()
    {
        // Act
        var problems = s_documents
            .SelectMany(document => document.Sections.SelectMany(section => section
                .Obligations
                .Where(obligation => !IdPattern()
                        .IsMatch(obligation.Id)
                    || !obligation.Id.StartsWith(Prefix(document, section), StringComparison.Ordinal))
                .Select(obligation => obligation.Id)))
            .Concat(
                s_documents
                    .SelectMany(document => document.Obligations)
                    .GroupBy(obligation => obligation.Id, StringComparer.Ordinal)
                    .Where(group => group.Count() > 1)
                    .Select(group => "duplicate " + group.Key))
            .ToArray();

        // Assert
        Assert.Empty(problems);
    }

    [Fact]
    public void Load_Statements_UseOnlyTheKnownStrengthsKindsAndLineRanges()
    {
        // Act
        var problems = s_documents
            .SelectMany(document => document.Sections.SelectMany(section => SectionProblems(document, section)))
            .ToArray();

        // Assert
        Assert.Empty(problems);
    }

    [Fact]
    public void Load_NotApplicableStatements_GiveAReasonAndNameNoTest()
    {
        // Act
        var problems = s_documents
            .SelectMany(document => document.Obligations)
            .Where(obligation => obligation.Applies
                ? obligation.Reason is not null
                : string.IsNullOrWhiteSpace(obligation.Reason) || obligation.Tests.Count > 0)
            .Select(obligation => obligation.Id)
            .ToArray();

        // Assert
        Assert.Empty(problems);
    }

    [Fact]
    public void Load_Notes_DescribeApplicableStatementsWithTheirTests()
    {
        // Act
        var problems = s_documents
            .SelectMany(document => document.Obligations)
            .Where(obligation => obligation.Note is not null
                && (!obligation.Applies || string.IsNullOrWhiteSpace(obligation.Note) || obligation.Tests.Count == 0))
            .Select(obligation => obligation.Id)
            .ToArray();

        // Assert
        Assert.Empty(problems);
    }

    [Fact]
    public void Load_NamedTests_ExistInTheBuiltTestAssemblies()
    {
        // Arrange
        var tests = TestMethodInventory.Load();

        // Act
        var unknown = s_documents
            .SelectMany(document => document.Obligations)
            .SelectMany(obligation => obligation
                .Tests
                .Where(name => !tests.ContainsKey(name))
                .Select(name => $"{obligation.Id}: {name}"))
            .ToArray();

        // Assert
        Assert.Empty(unknown);
    }

    [Fact]
    public void Render_CommittedView_MatchesTheCatalog()
    {
        // Arrange
        var expected = ConformanceView.Render(s_documents, TestMethodInventory.Load());

        // Act
        if (Environment.GetEnvironmentVariable("DOKA_SCIM_WRITE_CONFORMANCE") == "1")
        {
            Write(expected);
        }

        var stale = expected
            .Where(file => !File.Exists(ViewPath(file.Key)) || File.ReadAllText(ViewPath(file.Key)) != file.Value)
            .Select(file => file.Key)
            .Concat(
                Directory
                    .GetFiles(ConformanceCatalog.ViewDirectory, "*.md")
                    .Select(Path.GetFileName)
                    .Where(name => !expected.ContainsKey(Assert.IsType<string>(name, exactMatch: false)))
                    .Select(name => "unexpected " + name))
            .ToArray();

        // Assert
        Assert.Empty(stale);
    }

    private static IEnumerable<string> SectionProblems(
        ConformanceDocument document,
        ConformanceSection section
    )
    {
        if (!ConformanceCatalog.Kinds.Contains(section.Kind)
            || !IsRange(section.Lines)
            || !(section.Link == document.Page
                || section.Link.StartsWith(document.Page + "#", StringComparison.Ordinal)))
        {
            yield return $"{document.FileName} section {section.Number}";
        }

        foreach (var obligation in section.Obligations.Where(obligation
            => !ConformanceCatalog.Strengths.Contains(obligation.Strength)
            || !IsRange(obligation.Lines)
            || string.IsNullOrWhiteSpace(obligation.Statement)
            || string.IsNullOrWhiteSpace(obligation.Role)))
        {
            yield return obligation.Id;
        }
    }

    private static bool IsRange(
        IReadOnlyList<int> lines
    ) => lines is [> 0 and var start, var end] && end >= start;

    [GeneratedRegex("[^a-z0-9.]+")]
    private static partial Regex SectionSeparators();

    private static string Prefix(
        ConformanceDocument document,
        ConformanceSection section
    ) => $"{document.FileName}-{SectionSeparators().Replace(section.Number.ToLowerInvariant(), "-")}-";

    private static string ViewPath(
        string file
    ) => Path.Combine(ConformanceCatalog.ViewDirectory, file);

    private static void Write(
        IReadOnlyDictionary<string, string> files
    )
    {
        Directory.CreateDirectory(ConformanceCatalog.ViewDirectory);
        foreach (var (name, text) in files)
        {
            File.WriteAllText(ViewPath(name), text);
        }
    }

    [GeneratedRegex("^(rfc[0-9]+|draft-[a-z0-9-]+-[0-9]{2})-[a-z0-9.-]+-[0-9]{2,}$")]
    private static partial Regex IdPattern();

    [GeneratedRegex("^draft-[a-z0-9-]+-[0-9]{2}$")]
    private static partial Regex DraftPattern();
}
