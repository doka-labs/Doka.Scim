namespace Doka.Scim.Conformance.Tests;

/// <summary>Renders the conformance documents as a table of contents with the tests of every section.</summary>
internal static class ConformanceView
{
    private const string IndexFile = "README.md";

    internal static IReadOnlyDictionary<string, string> Render(
        IReadOnlyList<ConformanceDocument> documents,
        IReadOnlyDictionary<string, TestMethod> tests
    )
    {
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            [IndexFile] = Index(documents),
        };

        foreach (var document in documents)
        {
            files[document.FileName + ".md"] = Page(document, tests);
        }

        return files;
    }

    private static string Index(
        IReadOnlyList<ConformanceDocument> documents
    )
    {
        var text = new StringBuilder()
            .AppendLine("# RFC conformance")
            .AppendLine()
            .AppendLine("Every section of the binding RFCs with the statements it makes and the tests that prove")
            .AppendLine("them. The pages are generated from the files in `conformance/` and the built test")
            .AppendLine("assemblies; run the conformance tests with `DOKA_SCIM_WRITE_CONFORMANCE=1` to")
            .AppendLine("regenerate them.")
            .AppendLine("An applicable statement counts as proven only after a recorded proof review with the")
            .AppendLine("verdict proven, see")
            .AppendLine("[D-059](../decisions/D-059-count-a-statement-as-covered-only-when-a-test-proves-it.md).")
            .AppendLine("Every other applicable statement is open: its review found it not proven, or no review")
            .AppendLine("is recorded.")
            .AppendLine("[External SCIM testers](../reference/external-testers.md) shows the results of testers")
            .AppendLine("from other projects and why some of their checks do not pass.")
            .AppendLine()
            .AppendLine("| RFC | Title | Sections | Statements | Not applicable | Proven | Open |")
            .AppendLine("| --- | --- | ---: | ---: | ---: | ---: | ---: |");

        foreach (var document in documents)
        {
            var obligations = document.Obligations.ToArray();
            var notApplicable = obligations.Count(obligation => !obligation.Applies);
            var proven = obligations.Count(ConformanceReviews.IsProven);
            text
                .Append(CultureInfo.InvariantCulture, $"| [{document.Label}]({document.FileName}.md) ")
                .Append(
                    CultureInfo.InvariantCulture,
                    $"| [{document.Title}]({document.Page}) | {document.Sections.Count} ")
                .Append(CultureInfo.InvariantCulture, $"| {obligations.Length} | {notApplicable} | {proven} ")
                .AppendLine(CultureInfo.InvariantCulture, $"| {obligations.Count(ConformanceReviews.IsOpen)} |");
        }

        return text.ToString();
    }

    private static string Page(
        ConformanceDocument document,
        IReadOnlyDictionary<string, TestMethod> tests
    )
    {
        var text = new StringBuilder()
            .AppendLine(CultureInfo.InvariantCulture, $"# {document.Label}: {document.Title}")
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"Read the {document.Kind}: <{document.Page}>")
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"Line numbers refer to <{document.Source}>.")
            .AppendLine(CultureInfo.InvariantCulture, $"SHA-256 of that text: `{document.Sha256}`.")
            .AppendLine("Every section heading links to that section of the RFC.")
            .AppendLine()
            .AppendLine("## Contents")
            .AppendLine();

        foreach (var section in document.Sections)
        {
            var open = section.Obligations.Count(ConformanceReviews.IsOpen);
            text
                .Append(new string(' ', 2 * Depth(section.Number)))
                .Append(CultureInfo.InvariantCulture, $"- [{Heading(section)}](#{Anchor(section)})")
                .AppendLine(
                    open == 0
                        ? string.Empty
                        : $" ({open} open)");
        }

        foreach (var section in document.Sections)
        {
            AppendSection(text, section, tests);
        }

        return text.ToString();
    }

    private static void AppendSection(
        StringBuilder text,
        ConformanceSection section,
        IReadOnlyDictionary<string, TestMethod> tests
    )
    {
        text
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"<a id=\"{Anchor(section)}\"></a>")
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"## [{Heading(section)}]({section.Link})")
            .AppendLine()
            .AppendLine(CultureInfo.InvariantCulture, $"Lines {section.Lines[0]}-{section.Lines[1]}, {section.Kind}.");

        if (section.Obligations.Count == 0)
        {
            text
                .AppendLine()
                .AppendLine("This section states nothing to prove.");

            return;
        }

        text.AppendLine();
        foreach (var obligation in section.Obligations)
        {
            AppendObligation(text, obligation, tests);
        }
    }

    private static void AppendObligation(
        StringBuilder text,
        ConformanceObligation obligation,
        IReadOnlyDictionary<string, TestMethod> tests
    )
    {
        text.AppendLine(
            CultureInfo.InvariantCulture,
            $"- `{obligation.Id}` {obligation.Strength}, {obligation.Role}: {obligation.Statement}");

        if (!obligation.Applies)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"  - Not applicable: {obligation.Reason}");
            return;
        }

        if (obligation.Note is { } note)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"  - Provider behavior: {note}");
        }

        text.AppendLine(CultureInfo.InvariantCulture, $"  - {Verdict(obligation.Review)}");
        if (obligation.Tests.Count == 0)
        {
            text.AppendLine("  - No test referenced yet.");
            return;
        }

        foreach (var name in obligation.Tests)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"  - {TestLink(name, tests[name])}");
        }
    }

    private static string Verdict(
        ConformanceReview? review
    ) => review switch
    {
        { Verdict: ConformanceReviews.Proven } => $"Proven, reviewed {review.Date}.",
        { Verdict: ConformanceReviews.NotProven } => $"Open: not proven, reviewed {review.Date}.",
        _ => "Open: no proof review recorded.",
    };

    private static string TestLink(
        string name,
        TestMethod test
    )
    {
        var parts = name.Split('.');
        var label = $"`{parts[^2]}.{parts[^1]}`";
        var shared = test.Assembly == TestMethodInventory.SharedLibrary
            ? " (every database adapter)"
            : string.Empty;

        return test.SourceFile is null
            ? label + shared
            : $"[{label}](../../{test.SourceFile}){shared}";
    }

    private static string Heading(
        ConformanceSection section
    ) => char.IsDigit(section.Number[0])
        || section.Number.StartsWith("Appendix", StringComparison.Ordinal)
        || (section.Number.Length > 1 && section.Number[1] == '.')
            ? $"{section.Number} {section.Title}"
            : section.Title;

    private static int Depth(
        string number
    ) => char.IsDigit(number[0]) || (number.Length > 1 && number[1] == '.')
        ? number.Count(character => character == '.')
        : 0;

    private static string Anchor(
        ConformanceSection section
    ) => "section-"
        + new string(
            section
                .Number
                .ToLowerInvariant()
                .Select(character => char.IsLetterOrDigit(character)
                    ? character
                    : '-')
                .ToArray());
}
