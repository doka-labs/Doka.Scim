using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

var source = Path.GetFullPath(
    args.Length == 1
        ? args[0]
        : "src");

var projects = Directory.GetFiles(source, "*.csproj", SearchOption.AllDirectories);
if (projects.Length == 0)
{
    Console.Error.WriteLine("No product projects found in the source directory.");
    return 1;
}

var errors = 0;
var fileCount = 0;
var partialCount = 0;
foreach (var project in projects.Order(StringComparer.Ordinal))
{
    var arguments = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true };
    arguments.ArgumentList.Add("msbuild");
    arguments.ArgumentList.Add(project);
    arguments.ArgumentList.Add("-getItem:Compile");
    using var process = Process.Start(arguments) ?? throw new InvalidOperationException("MSBuild did not start.");
    var output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();
    if (process.ExitCode != 0)
    {
        return process.ExitCode;
    }

    using var items = JsonDocument.Parse(output);
    var sources = new Dictionary<string, (string Symbol, string? Parent, bool Partial)>(StringComparer.Ordinal);
    var annotations = new Dictionary<string, (string Path, int Count)>(StringComparer.Ordinal);

    // WHY: A namespace that only one file imports stays local to that file; once several files of the project
    // import it, it belongs in Imports.cs. Aliases always stay local.
    var localImports = new Dictionary<string, List<string>>(StringComparer.Ordinal);
    foreach (var item in items
        .RootElement
        .GetProperty("Items")
        .GetProperty("Compile")
        .EnumerateArray())
    {
        var path = item
            .GetProperty("FullPath")
            .GetString()
            ?? throw new InvalidDataException("A compile item has no FullPath.");

        var parent = item.TryGetProperty("DependentUpon", out var value)
            ? value.GetString()
            : null;

        var unit = CSharpSyntaxTree
            .ParseText(File.ReadAllText(path), new CSharpParseOptions(LanguageVersion.Preview))
            .GetCompilationUnitRoot();

        var isImports = Path.GetFileName(path) == "Imports.cs";
        foreach (var import in unit
            .DescendantNodes()
            .OfType<UsingDirectiveSyntax>())
        {
            if (import.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword) != isImports)
            {
                Error(path, "Place global imports in Imports.cs and only there.");
                continue;
            }

            if (isImports || import.Alias is not null)
            {
                continue;
            }

            var imported = (import.StaticKeyword.IsKind(SyntaxKind.StaticKeyword)
                    ? "static "
                    : string.Empty)
                + import.NamespaceOrType;

            if (!localImports.TryGetValue(imported, out var importers))
            {
                importers = [];
                localImports.Add(imported, importers);
            }

            importers.Add(path);
        }

        if (unit.ContainsDiagnostics)
        {
            Error(path, "Source does not parse.");
        }

        foreach (var typeDeclaration in unit
            .DescendantNodes()
            .OfType<MemberDeclarationSyntax>()
            .Where(node => node is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax))
        {
            var chain = typeDeclaration
                .AncestorsAndSelf()
                .OfType<MemberDeclarationSyntax>()
                .Where(node => node is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax)
                .Reverse()
                .ToArray();

            if (!chain.All(IsPublicType))
            {
                continue;
            }

            var namespaces = typeDeclaration
                .Ancestors()
                .OfType<BaseNamespaceDeclarationSyntax>()
                .Reverse()
                .Select(part => part.Name.ToString());

            var key = string.Join(".", namespaces.Concat(chain.Select(TypeName)));
            annotations.TryGetValue(key, out var seen);
            var count = typeDeclaration
                .AttributeLists
                .SelectMany(list => list.Attributes)
                .Count(attribute => attribute.Name.ToString() is "PublicAPI"
                    or "PublicAPIAttribute"
                    or "JetBrains.Annotations.PublicAPI"
                    or "JetBrains.Annotations.PublicAPIAttribute");

            annotations[key] = (seen.Path ?? path, seen.Count + count);
        }

        var declarations = unit
            .DescendantNodes(node => node is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax)
            .OfType<MemberDeclarationSyntax>()
            .Where(node => node is BaseTypeDeclarationSyntax or DelegateDeclarationSyntax)
            .ToArray();

        if (declarations.Length > 1)
        {
            Error(path, "Multiple independent type declarations.");
        }

        if (declarations.Length != 1)
        {
            if (!string.IsNullOrEmpty(parent))
            {
                Error(path, "Parent assigned to a file without one independent type.");
            }

            continue;
        }

        var declaration = declarations[0];
        var name = declaration is BaseTypeDeclarationSyntax type
            ? type.Identifier.ValueText
            : ((DelegateDeclarationSyntax)declaration).Identifier.ValueText;

        var arity = declaration is TypeDeclarationSyntax generic
            ? generic.Arity
            : declaration is DelegateDeclarationSyntax d
                ? d.Arity
                : 0;

        var scope = declaration
            .Ancestors()
            .OfType<BaseNamespaceDeclarationSyntax>()
            .Reverse()
            .Select(part => part.Name.ToString());

        var symbol = string.Join(".", scope.Append(name)) + "/" + arity;
        sources.Add(path, (symbol, parent, declaration.Modifiers.Any(SyntaxKind.PartialKeyword)));
    }

    foreach (var (imported, importers) in localImports.Where(pair => pair.Value.Count > 1))
    {
        foreach (var importer in importers)
        {
            Error(importer, $"Import {imported} in Imports.cs; {importers.Count} files use it.");
        }
    }

    fileCount += sources.Count;
    foreach (var (symbol, entry) in annotations.Where(pair => pair.Value.Count != 1))
    {
        Error(entry.Path, $"{symbol} has {entry.Count} PublicAPI annotations. Expected one across all declarations.");
    }

    var familySizes = sources
        .Values
        .GroupBy(file => file.Symbol)
        .ToDictionary(group => group.Key, group => group.Count());

    foreach (var (path, file) in sources)
    {
        var name = file
            .Symbol
            .Split('/')[0]
            .Split('.')[^1];

        var needsParent = file.Partial && familySizes[file.Symbol] > 1 && Path.GetFileName(path) != name + ".cs";
        if (!needsParent)
        {
            if (!string.IsNullOrEmpty(file.Parent))
            {
                Error(path, "Unexpected partial parent.");
            }

            continue;
        }

        partialCount++;
        if (string.IsNullOrEmpty(file.Parent)
            || !Path
                .GetFileName(path)
                .StartsWith(name + ".", StringComparison.Ordinal))
        {
            Error(path, "Missing partial metadata or unrelated topic filename.");
            continue;
        }

        var directory = Path.GetDirectoryName(path)
            ?? throw new InvalidDataException("A compile item lies outside a directory.");

        var parentPath = Path.GetFullPath(file.Parent, directory);
        if (!sources.TryGetValue(parentPath, out var owner)
            || !owner.Partial
            || file.Symbol != owner.Symbol
            || Path.GetFileName(parentPath) != name + ".cs")
        {
            Error(path, "Parent must declare the same partial type in its main file.");
        }
    }
}

Console.WriteLine(
    $"{projects.Length} product projects, {fileCount} type files, {partialCount} partial topics, {errors} errors.");

return errors == 0
    ? 0
    : 1;

static bool IsPublicType(
    MemberDeclarationSyntax type
) => type.Modifiers.Any(SyntaxKind.PublicKeyword)
    || (type.Parent is InterfaceDeclarationSyntax
        && !type.Modifiers.Any(token
            => token.Kind() is SyntaxKind.PrivateKeyword or SyntaxKind.InternalKeyword or SyntaxKind.ProtectedKeyword));

static string TypeName(
    MemberDeclarationSyntax member
) => member switch
{
    TypeDeclarationSyntax type => $"{type.Identifier.ValueText}/{type.Arity}",
    DelegateDeclarationSyntax type => $"{type.Identifier.ValueText}/{type.Arity}",
    BaseTypeDeclarationSyntax type => $"{type.Identifier.ValueText}/0",
    _ => throw new ArgumentOutOfRangeException(nameof(member)),
};

void Error(
    string path,
    string reason
)
{
    Console.Error.WriteLine($"{path}: {reason}");
    errors++;
}
