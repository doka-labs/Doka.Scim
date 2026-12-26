namespace Doka.AspNetCore.Scim.Tests.Hosting;

/// <summary>
/// The names the packages bring into an application: exported types, storage entities and tables all name SCIM, so a
/// host recognizes them next to its own.
/// </summary>
public sealed class ScimNamingTests
{
    private const string Prefix = "App_";

    private static readonly string[] s_typePrefixes = ["Scim", "IScim", "EfScim"];

    [Fact]
    public void ExportedTypes_OfThePackages_NameScim()
    {
        // Act
        var others = new[]
            {
                typeof(ScimUserNamePreparation).Assembly,
                typeof(ScimProvisioningScope).Assembly,
                typeof(ScimProviderExtensions).Assembly,
                typeof(ScimResourceRecord).Assembly,
                typeof(ScimSqliteExtensions).Assembly,
            }
            .Distinct()
            .SelectMany(assembly => assembly.GetExportedTypes())
            .Where(type => !type.IsNested
                && !s_typePrefixes.Any(prefix => type.Name.StartsWith(prefix, StringComparison.Ordinal)))
            .Select(type => type.FullName);

        // Assert
        Assert.Empty(others);
    }

    [Fact]
    public void Model_EntitiesAndTablesOfTheStore_NameScimAfterThePrefix()
    {
        // Arrange
        using var db = new DbContext(
            new DbContextOptionsBuilder().UseScimSqlite("Data Source=:memory:", Prefix)
                .Options);

        // Act
        var entities = db
            .Model
            .GetEntityTypes()
            .Where(entity => entity.ClrType.Assembly == typeof(ScimResourceRecord).Assembly)
            .Select(entity => (entity.ClrType.Name, Table: entity.GetTableName()))
            .ToArray();

        // Assert
        Assert.NotEmpty(entities);
        Assert.All(entities, entity => Assert.StartsWith("Scim", entity.Name, StringComparison.Ordinal));
        Assert.All(
            entities
                .Select(entity => entity.Table)
                .OfType<string>(),
            table => Assert.StartsWith(Prefix + "Scim", table, StringComparison.Ordinal));
    }
}
