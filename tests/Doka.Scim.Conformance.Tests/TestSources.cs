namespace Doka.Scim.Conformance.Tests;

/// <summary>
/// Gives the content of a named test: its declaration with attributes and body, and the member that supplies the
/// cases of a theory.
/// </summary>
internal sealed class TestSources
{
    private readonly Dictionary<string, string> _contents = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<SourceMember>> _files = new(StringComparer.Ordinal);
    private readonly IReadOnlyDictionary<string, TestMethod> _tests;

    internal TestSources(
        IReadOnlyDictionary<string, TestMethod> tests
    )
    {
        _tests = tests;
    }

    internal string Content(
        string test
    )
    {
        if (!_contents.TryGetValue(test, out var content))
        {
            content = Read(test);
            _contents.Add(test, content);
        }

        return content;
    }

    private string Read(
        string test
    )
    {
        if (!_tests.TryGetValue(test, out var method)
            || method.SourceFile is not { } file)
        {
            throw new InvalidDataException($"No source file is known for the test {test}.");
        }

        var parts = test.Split('.');

        return Content(Members(file), parts[^2], parts[^1], name => Siblings(file, name));
    }

    /// <summary>Returns the content of a test method from the members of its file.</summary>
    /// <param name="members">The members of the file that holds the body of the test.</param>
    /// <param name="type">The name of the test class.</param>
    /// <param name="method">The name of the test method.</param>
    /// <param name="elsewhere">Finds a member that supplies cases but is declared in another file.</param>
    internal static string Content(
        IReadOnlyList<SourceMember> members,
        string type,
        string method,
        Func<string, IReadOnlyList<SourceMember>> elsewhere
    )
    {
        var declarations = members
            .Where(member => member.Type == type && member.Head.Contains(method))
            .ToArray();

        if (declarations.Length == 0)
        {
            throw new InvalidDataException($"The declaration of the test {type}.{method} was not found.");
        }

        var cases = declarations
            .SelectMany(CaseSources)
            .SelectMany(name => Declarations(members, name, elsewhere));

        return string.Join(
            '\n',
            declarations
                .Concat(cases)
                .SelectMany(member => member.Tokens));
    }

    private static IReadOnlyList<SourceMember> Declarations(
        IReadOnlyList<SourceMember> members,
        string name,
        Func<string, IReadOnlyList<SourceMember>> elsewhere
    )
    {
        var local = members
            .Where(member => member.Head.Contains(name))
            .ToArray();

        var found = local.Length > 0
            ? local
            : elsewhere(name);

        return found.Count > 0
            ? found
            : throw new InvalidDataException($"The declaration of the theory data {name} was not found.");
    }

    // WHY: [MemberData(nameof(Cases))] and [MemberData(nameof(Data.Cases), MemberType = typeof(Data))] both name the
    // member as the last word before the first closing bracket.
    private static IEnumerable<string> CaseSources(
        SourceMember member
    )
    {
        for (var index = 0; index < member.Tokens.Count; index++)
        {
            if (member.Tokens[index] != "MemberData")
            {
                continue;
            }

            var end = index;
            while (member.Tokens[end] is not (")" or ","))
            {
                end++;
            }

            yield return member
                .Tokens[end - 1]
                .Trim('"');
        }
    }

    private SourceMember[] Siblings(
        string file,
        string name
    )
    {
        var project = string.Join(
            '/',
            file
                .Split('/')
                .Take(2));

        return Directory
            .GetFiles(Path.Combine(ConformanceCatalog.RepositoryRoot, project), "*.cs", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(path => Path.GetRelativePath(ConformanceCatalog.RepositoryRoot, path))
            .SelectMany(Members)
            .Where(member => member.Head.Contains(name))
            .ToArray();
    }

    private IReadOnlyList<SourceMember> Members(
        string file
    )
    {
        if (!_files.TryGetValue(file, out var members))
        {
            members = SourceMembers.Read(File.ReadAllText(Path.Combine(ConformanceCatalog.RepositoryRoot, file)));
            _files.Add(file, members);
        }

        return members;
    }
}
