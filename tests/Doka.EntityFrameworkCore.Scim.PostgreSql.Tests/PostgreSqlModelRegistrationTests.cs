using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Doka.EntityFrameworkCore.Scim.PostgreSql.Tests;

public sealed class PostgreSqlModelRegistrationTests
{
    // WHY: PostgreSQL limits names by bytes. This prefix is short in characters but pushes generated names over 63
    // bytes.
    private const string LongPrefix =
        "\u00c4\u00c4\u00c4\u00c4\u00c4\u00c4\u00c4\u00c4\u00c4\u00c4\u00c4\u00c4\u00c4\u00c4";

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
            options => options.UseNpgsql("Host=localhost", npgsql => npgsql.UseScim()),
            withScim);

        // Act
        using var models = registration.RegisterAgain();

        // Assert
        Assert.Equal(expected, models.RuntimeUserTable);
        Assert.Equal(expected, models.DesignTimeUserTable);
    }

    [Theory]
    [InlineData("MyApp_", true)]
    [InlineData("MyApp_", false)]
    [InlineData(LongPrefix, true)]
    [InlineData(LongPrefix, false)]
    public void Model_TablePrefix_KeepsEveryMembershipNameWithinTheIdentifierLimit(
        string prefix,
        bool providerFirst
    )
    {
        // Arrange
        var builder = new DbContextOptionsBuilder<PrefixContext>();
        if (providerFirst)
        {
            builder.UseNpgsql("Host=localhost", npgsql => npgsql.UseScim());
            builder.UseScimStore(prefix);
        }
        else
        {
            builder.UseScimStore(prefix);
            builder.UseNpgsql("Host=localhost", npgsql => npgsql.UseScim());
        }

        using var db = new PrefixContext(builder.Options);

        // Act
        var members = db.Model.FindEntityType(typeof(ScimGroupMemberRecord));

        // Assert
        Assert.NotNull(members);
        Assert.All(
            members
                .GetKeys()
                .Select(key => key.GetName())
                .Concat(
                    members
                        .GetIndexes()
                        .Select(index => index.GetDatabaseName()))
                .Concat(
                    members
                        .GetForeignKeys()
                        .Select(key => key.GetConstraintName())),
            name => Assert.InRange(Encoding.UTF8.GetByteCount(Assert.IsType<string>(name)), 1, 63));
    }

    [Fact]
    public void Context_PostgreSqlStore_RunsNoInterceptorOfTheSqliteAdapter()
    {
        // Arrange
        using var context = new DbContext(
            new DbContextOptionsBuilder()
                .UseNpgsql("Host=localhost", npgsql => npgsql.UseScim())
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

    private sealed class PrefixContext : DbContext
    {
        public PrefixContext(
            DbContextOptions<PrefixContext> options
        ) : base(options) { }
    }
}
