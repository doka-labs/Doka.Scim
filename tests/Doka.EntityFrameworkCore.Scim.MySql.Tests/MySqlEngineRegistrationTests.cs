namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed class MySqlEngineRegistrationTests
{
    private static readonly MySqlServerVersion s_version = MySqlServerVersion.MariaDb(new Version(12, 3));

    [Fact]
    public void UseScim_InsideTheProviderCallback_RegistersTheProviderLockingReads()
    {
        // Arrange
        using var context = new DbContext(
            new DbContextOptionsBuilder()
                .UseMySql("Server=localhost", s_version, mysql => mysql.UseScim())
                .UseScimStore("App_")
                .EnableServiceProviderCaching(false)
                .Options);

        // Act
        var locks = ((IInfrastructure<IServiceProvider>)context).Instance.GetService<IScimRowLocks>();

        // Assert
        Assert.Equal(
            "MySqlScimRowLocks",
            locks?.GetType()
                .Name);
    }

    [Fact]
    public void UseScimMySql_Shortcut_RegistersTheProviderLockingReads()
    {
        // Arrange
        using var context = new DbContext(
            new DbContextOptionsBuilder()
                .UseScimMySql("Server=localhost", "App_", s_version)
                .EnableServiceProviderCaching(false)
                .Options);

        // Act
        var locks = ((IInfrastructure<IServiceProvider>)context).Instance.GetService<IScimRowLocks>();

        // Assert
        Assert.Equal(
            "MySqlScimRowLocks",
            locks?.GetType()
                .Name);
    }

    [Fact]
    public void Context_InternalProviderWithoutTheEngineServices_FailsWithTheRegistrationHint()
    {
        // Arrange
        var configured = new DbContextOptionsBuilder()
            .UseMySql("Server=localhost", s_version, mysql => mysql.UseScim())
            .UseScimStore("App_");

        var services = new ServiceCollection();
        foreach (var extension in configured.Options.Extensions.Where(extension => extension is not ScimEngineOptions))
        {
            extension.ApplyServices(services);
        }

        services.AddScimStoreServices("App_");
        using var provider = services.BuildServiceProvider();
        var options = configured.UseInternalServiceProvider(provider)
            .Options;

        // Act
        var error = Record.Exception(() =>
        {
            using var context = new DbContext(options);
            _ = context.Model;
        });

        // Assert
        Assert.Equal(
            "Register the SCIM services with AddScimStoreServicesFromOptions on the internal EF service provider.",
            Assert.IsType<InvalidOperationException>(error)
                .Message);
    }

    [Fact]
    public void Context_MySqlStore_RunsNoInterceptorOfTheSqliteAdapter()
    {
        // Arrange
        using var context = new DbContext(
            new DbContextOptionsBuilder()
                .UseMySql("Server=localhost", s_version, mysql => mysql.UseScim())
                .UseScimStore("App_")
                .EnableServiceProviderCaching(false)
                .Options);

        // Act
        var interceptors = ((IInfrastructure<IServiceProvider>)context)
            .Instance
            .GetServices<IInterceptor>()
            .Select(interceptor => interceptor.GetType()
                .Name)
            .ToArray();

        // Assert
        Assert.Contains(nameof(ScimServerCheckInterceptor), interceptors);
        Assert.DoesNotContain(interceptors, name => name.Contains("Sqlite", StringComparison.Ordinal));
    }
}
