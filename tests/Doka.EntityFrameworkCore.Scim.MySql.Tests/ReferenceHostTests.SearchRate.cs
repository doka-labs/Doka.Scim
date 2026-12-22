namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

/// <summary>The Scim:SearchRate section replaces the search budgets of the reference host.</summary>
public sealed partial class ReferenceHostTests
{
    [Fact]
    public async Task Search_ConfiguredClientBudgetExhausted_Returns429()
    {
        // Arrange
        var cancellationToken = TestCancellationToken;
        await using var host = await ReferenceHost.StartAsync(
            this,
            "migrated",
            new Dictionary<string, string?>
            {
                ["Scim:SearchRate:Client:Capacity"] = "1",
                ["Scim:SearchRate:Client:Replenishment"] = "1",
                ["Scim:SearchRate:Client:Period"] = "01:00:00",
            });

        // Act
        using var first = await host.SendAsync(HttpMethod.Get, "Users?count=0", "reader", cancellationToken);
        using var second = await host.SendAsync(HttpMethod.Get, "Users?count=0", "reader", cancellationToken);

        // Assert
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.TooManyRequests), (first.StatusCode, second.StatusCode));
    }

    [Fact]
    public async Task Search_ConfiguredBudgetAboveDefault_AdmitsBurstBeyondDefault()
    {
        // Arrange
        var cancellationToken = TestCancellationToken;
        await using var host = await ReferenceHost.StartAsync(
            this,
            "migrated",
            new Dictionary<string, string?>
            {
                ["Scim:SearchRate:Client:Capacity"] = "20",
                ["Scim:SearchRate:Client:Replenishment"] = "1",
                ["Scim:SearchRate:Client:Period"] = "01:00:00",
            });

        // Act
        var statuses = new List<HttpStatusCode>();
        for (var index = 0; index < 15; index++)
        {
            using var response = await host.SendAsync(HttpMethod.Get, "Users?count=0", "reader", cancellationToken);
            statuses.Add(response.StatusCode);
        }

        // Assert
        Assert.All(statuses, status => Assert.Equal(HttpStatusCode.OK, status));
    }
}
