using Microsoft.Extensions.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimStartupValidationTests
{
    // WHY: ASP.NET Core validates every registration of a host in the Development environment, so a registration
    // that needs an optional host contract would stop each application that does not use the feature.
    [Fact]
    public async Task Build_DevelopmentHostWithoutOptionalContracts_ThrowsNoValidationError()
    {
        // Arrange
        var builder = WebApplication.CreateBuilder(
            new WebApplicationOptions { EnvironmentName = Environments.Development });

        builder.Services.AddDbContext<HostContext>(options => options.UseSqlite(
            "Data Source=:memory:",
            provider => provider.UseScim()));

        builder.Services.AddScimResourceStore<HostContext>();
        builder.Services.AddScimProvider();

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            await using var app = builder.Build();
        });

        // Assert
        Assert.Null(error);
    }

    private sealed class HostContext : DbContext
    {
        public HostContext(
            DbContextOptions<HostContext> options
        ) : base(options) { }
    }
}
