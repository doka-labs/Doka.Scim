using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Doka.EntityFrameworkCore.Scim.SqlServer.Tests;

public sealed class SqlServerModelRegistrationTests
{
    [Theory]
    [InlineData(true, ScimRepeatedProviderRegistration.Prefix + "ScimUsers")]
    [InlineData(false, null)]
    public void ApplyServices_ProviderRegisteredAgain_KeepsTheConfiguredRuntimeAndDesignModels(
        bool withScim,
        string? expected
    )
    {
        // Arrange
        var registration = new ScimRepeatedProviderRegistration(
            options => options.UseSqlServer(
                "Server=localhost",
                sql => sql
                    .UseCompatibilityLevel(150)
                    .UseScim()),
            withScim);

        // Act
        using var models = registration.RegisterAgain();

        // Assert
        Assert.Equal(expected, models.RuntimeUserTable);
        Assert.Equal(expected, models.DesignTimeUserTable);
    }

    [Fact]
    public void Context_SqlServerStore_RunsNoInterceptorOfTheSqliteAdapter()
    {
        // Arrange
        using var context = new DbContext(
            new DbContextOptionsBuilder()
                .UseSqlServer("Server=localhost", sql => sql.UseScim())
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
