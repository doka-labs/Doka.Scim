namespace Doka.AspNetCore.Scim.Tests.SearchRate;

public sealed partial class ScimSearchRateTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(3)]
    public async Task Search_WeightOutsideTheConfiguredRange_Returns500WithoutUsingTheStorage(
        int weight
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var modes = new FaultSwitch();
        var host = await StartAsync(
            new ScimSearchRateOptions
            {
                MaximumWeight = 2,
                Weight = (_, _) => weight,
            },
            services => ReplaceStore(services, modes),
            cancellationToken);

        // Act
        var reply = await GetAsync(host, Users, "a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, reply.Status);
        Assert.Equal(0, modes.Calls);
    }

    [Fact]
    public async Task Search_GetAndPostOfTheSameWeightedSearch_ChargeTheSameUnits()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(
            new ScimSearchRateOptions
            {
                Acquisition = ScimSearchRateAcquisition.ClientOnly,
                Client = new ScimSearchRateBudget(4, 1, TimeSpan.FromDays(1)),
                MaximumWeight = 2,
                Weight = (_, _) => 2,
            },
            cancellationToken);

        // Act
        var viaGet = await GetAsync(host, Users, "a", cancellationToken);
        var viaPost = await PostAsync(host, "Users/.search", "a", Search, cancellationToken);
        var beyond = await GetAsync(host, Users, "a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, viaGet.Status);
        Assert.Equal(HttpStatusCode.OK, viaPost.Status);
        AssertRejected(HttpStatusCode.TooManyRequests, beyond);
    }
}
