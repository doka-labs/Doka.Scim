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
}
