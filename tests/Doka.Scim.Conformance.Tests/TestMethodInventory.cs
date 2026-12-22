using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace Doka.Scim.Conformance.Tests;

/// <summary>One test method found in a built test assembly, with the source file that declares it.</summary>
internal sealed record TestMethod(
    string Name,
    string Assembly,
    string? SourceFile
);

/// <summary>Reads the test methods of the built test assemblies from their metadata and portable PDBs.</summary>
internal static class TestMethodInventory
{
    private const string DeterministicRoot = "/_/";
    private const string SpecificationLibrary = "Doka.EntityFrameworkCore.Scim.Specification";

    internal static string SharedLibrary => SpecificationLibrary;

    internal static IReadOnlyDictionary<string, TestMethod> Load()
    {
        var methods = new Dictionary<string, TestMethod>(StringComparer.Ordinal);
        foreach (var assembly in AssemblyPaths())
        {
            foreach (var method in Read(assembly))
            {
                methods.TryAdd(method.Name, method);
            }
        }

        return methods;
    }

    // WHY: A ContinuousIntegrationBuild writes deterministic source paths into the PDB, so the repository root
    // appears there as "/_/" and the document path below it is already relative to the repository.
    // https://learn.microsoft.com/dotnet/core/project-sdk/msbuild-props#continuousintegrationbuild
    internal static string RepositoryPath(
        string document
    ) => (document.StartsWith(DeterministicRoot, StringComparison.Ordinal)
        ? document[DeterministicRoot.Length..]
        : Path.GetRelativePath(ConformanceCatalog.RepositoryRoot, document)).Replace('\\', '/');

    // WHY: Every test project builds into artifacts/bin/<project>/<configuration>, the layout of this repository.
    // The catalog reads the same configuration it was built in.
    private static IEnumerable<string> AssemblyPaths()
    {
        var own = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        var configuration = own.Name;
        var bin = Assert.IsType<DirectoryInfo>(
            Assert.IsType<DirectoryInfo>(own.Parent, exactMatch: false)
                .Parent,
            exactMatch: false);

        var tests = Path.Combine(ConformanceCatalog.RepositoryRoot, "tests");
        foreach (var project in Directory
            .GetDirectories(tests)
            .Select(Path.GetFileName)
            .Order(StringComparer.Ordinal))
        {
            if (project is null
                || project == own.Parent.Name
                || !File.Exists(Path.Combine(tests, project, project + ".csproj"))
                || !(project.EndsWith(".Tests", StringComparison.Ordinal) || project == SpecificationLibrary))
            {
                continue;
            }

            var path = Path.Combine(bin.FullName, project, configuration, project + ".dll");
            yield return File.Exists(path)
                ? path
                : throw new FileNotFoundException($"Build {project} before the conformance catalog runs.", path);
        }
    }

    private static List<TestMethod> Read(
        string path
    )
    {
        using var stream = File.OpenRead(path);
        using var pe = new PEReader(stream);
        var metadata = pe.GetMetadataReader();
        var pdbPath = Path.ChangeExtension(path, ".pdb");
        using var pdbStream = File.Exists(pdbPath)
            ? File.OpenRead(pdbPath)
            : null;

        using var pdbProvider = pdbStream is null
            ? null
            : MetadataReaderProvider.FromPortablePdbStream(pdbStream);

        var pdb = pdbProvider?.GetMetadataReader();
        var assembly = Path.GetFileNameWithoutExtension(path);
        List<TestMethod> found = [];
        foreach (var typeHandle in metadata.TypeDefinitions)
        {
            var type = metadata.GetTypeDefinition(typeHandle);
            foreach (var methodHandle in type.GetMethods())
            {
                var method = metadata.GetMethodDefinition(methodHandle);
                if (!IsTest(metadata, method))
                {
                    continue;
                }

                var name = TypeName(metadata, type) + "." + metadata.GetString(method.Name);
                found.Add(
                    new TestMethod(
                        name,
                        assembly,
                        pdb is null
                            ? null
                            : SourceFile(metadata, pdb, type, method)));
            }
        }

        return found;
    }

    private static bool IsTest(
        MetadataReader metadata,
        MethodDefinition method
    ) => method
        .GetCustomAttributes()
        .Select(handle => AttributeTypeName(metadata, metadata.GetCustomAttribute(handle)))
        .Any(name => name is "Xunit.FactAttribute" or "Xunit.TheoryAttribute");

    private static string? AttributeTypeName(
        MetadataReader metadata,
        CustomAttribute attribute
    )
    {
        if (attribute.Constructor.Kind != HandleKind.MemberReference)
        {
            return null;
        }

        var parent = metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor)
            .Parent;

        if (parent.Kind != HandleKind.TypeReference)
        {
            return null;
        }

        var reference = metadata.GetTypeReference((TypeReferenceHandle)parent);

        return metadata.GetString(reference.Namespace) + "." + metadata.GetString(reference.Name);
    }

    private static string TypeName(
        MetadataReader metadata,
        TypeDefinition type
    )
    {
        var name = metadata.GetString(type.Name);
        var tick = name.IndexOf('`', StringComparison.Ordinal);
        name = tick < 0
            ? name
            : name[..tick];

        var declaring = type.GetDeclaringType();

        return declaring.IsNil
            ? metadata.GetString(type.Namespace) + "." + name
            : TypeName(metadata, metadata.GetTypeDefinition(declaring)) + "." + name;
    }

    // WHY: The compiler moves the body of an async test into the MoveNext method of a nested state machine, so the
    // sequence points that name the source file sit there and not on the test method itself.
    private static string? SourceFile(
        MetadataReader metadata,
        MetadataReader pdb,
        TypeDefinition type,
        MethodDefinition method
    )
    {
        var methodName = metadata.GetString(method.Name);
        var candidates = new List<MethodDefinitionHandle> { MethodHandle(metadata, type, method) };
        foreach (var nested in type.GetNestedTypes())
        {
            var machine = metadata.GetTypeDefinition(nested);
            if (metadata
                .GetString(machine.Name)
                .StartsWith($"<{methodName}>d__", StringComparison.Ordinal))
            {
                candidates.AddRange(machine.GetMethods());
            }
        }

        return candidates
            .Select(handle => DocumentOf(pdb, handle))
            .FirstOrDefault(document => document is not null);
    }

    private static MethodDefinitionHandle MethodHandle(
        MetadataReader metadata,
        TypeDefinition type,
        MethodDefinition method
    ) => type
        .GetMethods()
        .First(handle => metadata.GetMethodDefinition(handle)
                .Name
            == method.Name
            && metadata.GetMethodDefinition(handle)
                .Signature
            == method.Signature);

    private static string? DocumentOf(
        MetadataReader pdb,
        MethodDefinitionHandle handle
    )
    {
        var debug = pdb.GetMethodDebugInformation(handle.ToDebugInformationHandle());
        foreach (var point in debug.GetSequencePoints())
        {
            if (point.IsHidden)
            {
                continue;
            }

            return RepositoryPath(
                pdb.GetString(
                    pdb.GetDocument(point.Document)
                        .Name));
        }

        return null;
    }
}
