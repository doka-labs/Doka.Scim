using Microsoft.EntityFrameworkCore.Metadata;

namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

/// <summary>
/// A host changes one part of the device grant tables in its own model configuration. The store must refuse such a
/// model, because its access checks would otherwise read rights from tables that no longer guarantee them.
/// </summary>
public sealed class SqliteScimDeviceGrantModelTests
{
    private const string Stale = "The SCIM device grant or creator lifecycle model is stale.";

    [Fact]
    public void Model_UnchangedDeviceGrantTables_IsAccepted()
    {
        // Arrange
        // Act
        var error = Build(_ => { });

        // Assert
        Assert.Null(error);
    }

    [Theory]
    [InlineData(typeof(ScimDeviceGrant))]
    [InlineData(typeof(ScimDeviceGrantGeneration))]
    [InlineData(typeof(ScimDeviceGrantChange))]
    [InlineData(typeof(ScimDeviceGrantBasis))]
    [InlineData(typeof(ScimDeviceCreatorHold))]
    public void Model_TableRemoved_IsRefused(
        Type type
    )
    {
        // Arrange
        // Act
        var error = Build(model => model.RemoveEntityType(Entity(model, type)));

        // Assert
        AssertStale(error);
    }

    [Theory]
    [InlineData(typeof(ScimDeviceGrant), "")]
    [InlineData(typeof(ScimDeviceGrant), "StorageKey")]
    [InlineData(typeof(ScimDeviceGrant), "Read,ActorKey")]
    [InlineData(typeof(ScimDeviceGrant), "StorageKey,Read")]
    [InlineData(typeof(ScimDeviceGrantGeneration), "")]
    [InlineData(typeof(ScimDeviceGrantGeneration), "ActorKey,Revision")]
    [InlineData(typeof(ScimDeviceGrantGeneration), "Revision")]
    [InlineData(typeof(ScimDeviceGrantChange), "")]
    [InlineData(typeof(ScimDeviceGrantChange), "ActorKey")]
    [InlineData(typeof(ScimDeviceGrantChange), "UtcTicks,Revision")]
    [InlineData(typeof(ScimDeviceGrantChange), "ActorKey,UtcTicks")]
    [InlineData(typeof(ScimDeviceGrantBasis), "")]
    [InlineData(typeof(ScimDeviceGrantBasis), "StorageKey,ActorKey")]
    [InlineData(typeof(ScimDeviceGrantBasis), "Read,ActorKey,BasisKey")]
    [InlineData(typeof(ScimDeviceGrantBasis), "StorageKey,Read,BasisKey")]
    [InlineData(typeof(ScimDeviceGrantBasis), "StorageKey,ActorKey,Read")]
    [InlineData(typeof(ScimDeviceCreatorHold), "")]
    [InlineData(typeof(ScimDeviceCreatorHold), "ActorKey,Revision")]
    [InlineData(typeof(ScimDeviceCreatorHold), "Revision")]
    public void Model_OtherPrimaryKey_IsRefused(
        Type type,
        string columns
    )
    {
        // Arrange
        // Act
        var error = Build(model =>
        {
            var entity = Entity(model, type);
            var key = columns
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(entity.GetProperty)
                .ToArray();

            entity.SetPrimaryKey(
                key.Length == 0
                    ? null
                    : key);
        });

        // Assert
        AssertStale(error);
    }

    [Theory]
    [InlineData(typeof(ScimDeviceGrant), "Read")]
    [InlineData(typeof(ScimDeviceGrantGeneration), "Revision")]
    [InlineData(typeof(ScimDeviceGrantChange), "Reason")]
    [InlineData(typeof(ScimDeviceGrantBasis), "CreatorDerived")]
    [InlineData(typeof(ScimDeviceCreatorHold), "Revision")]
    [InlineData(typeof(ScimDeviceCreatorHold), "Paused")]
    public void Model_ColumnRemoved_IsRefused(
        Type type,
        string column
    )
    {
        // Arrange
        // Act
        var error = Build(model => Entity(model, type)
            .RemoveProperty(column));

        // Assert
        AssertStale(error);
    }

    [Theory]
    [InlineData(typeof(ScimDeviceGrantGeneration))]
    [InlineData(typeof(ScimDeviceCreatorHold))]
    public void Model_RevisionWithoutConcurrencyCheck_IsRefused(
        Type type
    )
    {
        // Arrange
        // Act
        var error = Build(model => Entity(model, type)
            .GetProperty("Revision")
            .IsConcurrencyToken = false);

        // Assert
        AssertStale(error);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("restricted")]
    [InlineData("other column")]
    [InlineData("two columns")]
    [InlineData("other table")]
    public void Model_BasisNotOwnedByItsResource_IsRefused(
        string link
    )
    {
        // Arrange
        // Act
        var error = Build(model =>
        {
            var bases = Entity(model, typeof(ScimDeviceGrantBasis));
            var owned = Assert.Single(bases.GetForeignKeys());
            var resource = owned.PrincipalEntityType;
            if (link == "restricted")
            {
                owned.DeleteBehavior = DeleteBehavior.Restrict;

                return;
            }

            var resourceKey = owned.PrincipalKey;
            bases.RemoveForeignKey(owned);
            switch (link)
            {
                case "other column":
                    bases.AddForeignKey([bases.GetProperty("ActorKey")], resourceKey, resource)
                        .DeleteBehavior = DeleteBehavior.Cascade;

                    break;
                case "two columns":
                    var pair = resource.AddKey(
                    [
                        resource.GetProperty("StorageKey"),
                        resource.GetProperty("InventoryDigest"),
                    ]);

                    var columns = new[] { bases.GetProperty("StorageKey"), bases.GetProperty("ActorKey") };
                    bases.AddForeignKey(columns, pair, resource)
                        .DeleteBehavior = DeleteBehavior.Cascade;

                    break;
                case "other table":
                    var holds = Entity(model, typeof(ScimDeviceCreatorHold));
                    bases.AddForeignKey(
                            [bases.GetProperty("StorageKey")],
                            Assert.IsType<IMutableKey>(holds.FindPrimaryKey(), exactMatch: false),
                            holds)
                        .DeleteBehavior = DeleteBehavior.Cascade;

                    break;
            }
        });

        // Assert
        AssertStale(error);
    }

    [Theory]
    [InlineData("ActorKey,StorageKey", "")]
    [InlineData("ActorKey,StorageKey", "ActorKey")]
    [InlineData("ActorKey,StorageKey", "ActorKey,Read")]
    [InlineData("ActorKey,StorageKey", "Read,StorageKey")]
    [InlineData("BasisKey,ActorKey", "")]
    [InlineData("BasisKey,ActorKey", "BasisKey")]
    [InlineData("BasisKey,ActorKey", "BasisKey,Read")]
    [InlineData("BasisKey,ActorKey", "Read,ActorKey")]
    public void Model_AccessIndexOfTheBasesChanged_IsRefused(
        string expected,
        string columns
    )
    {
        // Arrange
        // Act
        var error = Build(model =>
        {
            var bases = Entity(model, typeof(ScimDeviceGrantBasis));
            bases.RemoveIndex(
                bases
                    .GetIndexes()
                    .Single(index => string.Join(
                            ',',
                            index.Properties.Select(property => property.Name))
                        == expected));

            var replacement = columns
                .Split(',', StringSplitOptions.RemoveEmptyEntries)
                .Select(bases.GetProperty)
                .ToArray();

            if (replacement.Length > 0)
            {
                bases.AddIndex(replacement);
            }
        });

        // Assert
        AssertStale(error);
    }

    private static IMutableEntityType Entity(
        IMutableModel model,
        Type type
    ) => Assert.IsType<IMutableEntityType>(model.FindEntityType(type), exactMatch: false);

    private static void AssertStale(
        Exception? error
    ) => Assert.Equal(
        Stale,
        Assert.IsType<InvalidOperationException>(error)
            .Message);

    private static Exception? Build(
        Action<IMutableModel> change
    )
    {
        var options = new DbContextOptionsBuilder();
        options.UseScimSqlite("Data Source=:memory:", "Host_");

        // WHY: The provider would otherwise reuse the model of the first case for every later one.
        options.EnableServiceProviderCaching(false);
        using var context = new ChangedModelContext(options.Options, change);

        return Record.Exception(() => _ = context.Model);
    }

    private sealed class ChangedModelContext : DbContext
    {
        private readonly Action<IMutableModel> _change;

        internal ChangedModelContext(
            DbContextOptions options,
            Action<IMutableModel> change
        ) : base(options)
        {
            _change = change;
        }

        protected override void OnModelCreating(
            ModelBuilder modelBuilder
        ) => _change(modelBuilder.Model);
    }
}
