using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>The scaffolded migrations of a host up to one version, compiled with the latest snapshot.</summary>
internal sealed class ScimMigrationChain
{
    internal ScimMigrationChain(
        ScimMigrationStage stage,
        IReadOnlyList<string> ids,
        IReadOnlyList<string> sources,
        string snapshot
    )
    {
        Stage = stage;
        Ids = ids;
        Sources = sources;
        Assembly = Compile(sources.Append(snapshot));
    }

    /// <summary>Gets the version of the host model the last migration leads to.</summary>
    internal ScimMigrationStage Stage { get; }

    /// <summary>Gets the migration ids in the order they were scaffolded.</summary>
    internal IReadOnlyList<string> Ids { get; }

    /// <summary>Gets the sources of the migrations and their designer files, without the snapshot.</summary>
    internal IReadOnlyList<string> Sources { get; }

    /// <summary>Gets the assembly EF Core reads the migrations from.</summary>
    internal Assembly Assembly { get; }

    /// <summary>Creates the last migration of the chain.</summary>
    internal Migration Last(
        DbContext context
    )
    {
        var migrations = context.GetService<IMigrationsAssembly>();

        return migrations.CreateMigration(migrations.Migrations[Ids[^1]], context.Database.ProviderName ?? "");
    }

    /// <summary>Gets the operations of the last migration.</summary>
    internal MigrationOperation[] LastOperations(
        DbContext context
    ) => Last(context)
        .UpOperations
        .ToArray();

    private static Assembly Compile(
        IEnumerable<string> sources
    )
    {
        // WHY: The generated sources use the provider and the SafeMigrations adapter, which only the test application
        // references; the runtime lists every assembly the application can load.
        var references = (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(path => MetadataReference.CreateFromFile(path));

        var compilation = CSharpCompilation.Create(
            $"ScimGeneratedMigrations_{Guid.NewGuid():N}",
            sources.Select(source => CSharpSyntaxTree.ParseText(source)),
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.True(
            result.Success,
            string.Join(
                Environment.NewLine,
                result.Diagnostics.Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)));

        stream.Position = 0;

        return AssemblyLoadContext.Default.LoadFromStream(stream);
    }
}
