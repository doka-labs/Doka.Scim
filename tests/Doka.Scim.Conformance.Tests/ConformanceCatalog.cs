namespace Doka.Scim.Conformance.Tests;

/// <summary>Locates the repository and reads every conformance document in it.</summary>
internal static class ConformanceCatalog
{
    internal static readonly string[] Strengths =
        ["MUST", "MUST NOT", "SHOULD", "SHOULD NOT", "MAY", "descriptive", "context"];

    internal static readonly string[] Kinds =
        ["normative", "mixed", "informative", "example", "registry", "references", "legal"];

    private static readonly JsonSerializerOptions s_options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    internal static string RepositoryRoot { get; } = FindRepositoryRoot();

    private static string DocumentDirectory => Path.Combine(RepositoryRoot, "conformance");

    internal static string ViewDirectory => Path.Combine(RepositoryRoot, "docs", "conformance");

    internal static IReadOnlyList<ConformanceDocument> Load() => Directory
        .GetFiles(DocumentDirectory, "*.json")
        .Order(StringComparer.Ordinal)
        .Select(path => JsonSerializer.Deserialize<ConformanceDocument>(File.ReadAllText(path), s_options)
            ?? throw new InvalidDataException($"{Path.GetFileName(path)} is empty."))
        .OrderBy(document => document.Rfc ?? int.MaxValue)
        .ThenBy(document => document.Draft, StringComparer.Ordinal)
        .ToArray();

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
            directory is not null;
            directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Doka.Scim.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("The repository root with Doka.Scim.slnx was not found.");
    }
}
