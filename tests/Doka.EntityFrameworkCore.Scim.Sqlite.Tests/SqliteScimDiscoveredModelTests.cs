using Doka.EntityFrameworkCore.Scim.Sqlite.Tests;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;

[assembly:
    DbContextModel(
        typeof(SqliteScimDiscoveredModelTests.DiscoveryContext),
        typeof(SqliteScimDiscoveredModelTests.ModelHolder))]

namespace Doka.EntityFrameworkCore.Scim.Sqlite.Tests;

public sealed class SqliteScimDiscoveredModelTests
{
    [Fact]
    public void Model_PrefixOfTheCompiledModelWithUntypedOptions_IsTheCompiledModel()
    {
        // Arrange
        using var matching = new DiscoveryContext(Options("Original_"));

        // Act
        var model = matching.Model;

        // Assert
        Assert.Same(ModelHolder.Instance, model);
    }

    [Fact]
    public void Model_AnotherPrefixWithUntypedOptions_Throws()
    {
        // Arrange
        using var matching = new DiscoveryContext(Options("Original_"));
        _ = matching.Model;
        using var mismatch = new DiscoveryContext(Options("Other_"));

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => mismatch.Model);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Fact]
    public void Model_PrefixOfTheCompiledModelAgain_IsTheSameModel()
    {
        // Arrange
        using var matching = new DiscoveryContext(Options("Original_"));
        var first = matching.Model;
        using var repeated = new DiscoveryContext(Options("Original_"));

        // Act
        var model = repeated.Model;

        // Assert
        Assert.Same(first, model);
    }

    [Fact]
    public void Model_ReplacedInitializerWithAnotherPrefix_Throws()
    {
        // Arrange
        var options = new DbContextOptionsBuilder()
            .UseSqlite("Data Source=:memory:", provider => provider.UseScim())
            .UseScimStore("Other_")
            .ReplaceService<IModelRuntimeInitializer, RelationalModelRuntimeInitializer>()
            .Options;

        // Act
        // WHY: EF validates the options when the context is constructed, before the model is built.
        var error = Record.Exception(() =>
        {
            using var mismatch = new DiscoveryContext(options);

            return mismatch.Model;
        });

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Fact]
    public void Model_ExternallyRegisteredInitializerWithAnotherPrefix_Throws()
    {
        // Arrange
        using var root = HostServices();
        using var db = new DiscoveryContext(HostOptions(root));

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => db.Model);

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    [Fact]
    public void Model_ExternallyRegisteredInitializer_RunsBeforeTheCompiledModelBindingCheck()
    {
        // Arrange
        using var root = HostServices();
        using var db = new DiscoveryContext(HostOptions(root));

        // Act
        // WHY: The callback runs during this call, before the captured value is disposed.
        // ReSharper disable once AccessToDisposedClosure
        _ = Record.Exception(() => db.Model);

        // Assert
        Assert.Same(
            ModelHolder.Instance,
            root.GetRequiredService<HostInitializer>()
                .LastModel);
    }

    private static DbContextOptions Options(
        string prefix
    ) => new DbContextOptionsBuilder()
        .UseSqlite("Data Source=:memory:", provider => provider.UseScim())
        .UseScimStore(prefix)
        .Options;

    /// <summary>Builds internal services whose model initializer is registered by the host itself.</summary>
    private static ServiceProvider HostServices()
    {
        var services = new ServiceCollection().AddConfiguredProvider(Options("Other_"));
        services.AddSingleton<HostInitializer>();
        services.AddSingleton<IModelRuntimeInitializer>(sp => sp.GetRequiredService<HostInitializer>());
        services.AddScimStoreServices("Other_");

        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    private static DbContextOptions HostOptions(
        ServiceProvider root
    ) => new DbContextOptionsBuilder()
        .UseSqlite("Data Source=:memory:", provider => provider.UseScim())
        .UseInternalServiceProvider(root)
        .UseScimStore("Other_")
        .Options;

    private sealed class HostInitializer : RelationalModelRuntimeInitializer
    {
        public HostInitializer(
            ModelRuntimeInitializerDependencies dependencies,
            RelationalModelRuntimeInitializerDependencies relational
        ) : base(dependencies, relational) { }

        internal IModel? LastModel { get; private set; }

        public override IModel Initialize(
            IModel model,
            bool designTime = true,
            IDiagnosticsLogger<DbLoggerCategory.Model.Validation>? validationLogger = null
        )
        {
            LastModel = model;
            return base.Initialize(model, designTime, validationLogger);
        }
    }

    internal sealed class DiscoveryContext : DbContext
    {
        public DiscoveryContext(
            DbContextOptions options
        ) : base(options) { }
    }

    internal static class ModelHolder
    {
        public static IModel Instance { get; } = Build();

        private static IModel Build()
        {
            var options = new DbContextOptionsBuilder()
                .UseSqlite("Data Source=:memory:", provider => provider.UseScim())
                .UseScimStore("Original_")
                .Options;

            using var source = new DbContext(options);

            return source.Model;
        }
    }
}
