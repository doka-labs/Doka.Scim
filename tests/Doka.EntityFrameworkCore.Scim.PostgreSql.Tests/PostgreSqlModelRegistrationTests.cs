namespace Doka.EntityFrameworkCore.Scim.PostgreSql.Tests;

public sealed class PostgreSqlModelRegistrationTests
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
            options => options.UseNpgsql("Host=localhost", npgsql => npgsql.UseScim()),
            withScim);

        // Act
        using var models = registration.RegisterAgain();

        // Assert
        Assert.Equal(expected, models.RuntimeUserTable);
        Assert.Equal(expected, models.DesignTimeUserTable);
    }
}
