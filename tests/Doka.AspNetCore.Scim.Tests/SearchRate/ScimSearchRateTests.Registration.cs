using Doka.AspNetCore.Scim.Search;

namespace Doka.AspNetCore.Scim.Tests.SearchRate;

public sealed partial class ScimSearchRateTests
{
    [Theory]
    [InlineData(-1)]
    [InlineData(11)]
    public void AddScimSearchRate_InitialCreditOutsideTheCapacity_ThrowsInvalidOperation(
        int initialCredit
    )
    {
        // Arrange
        var services = new ServiceCollection();
        var options = new ScimSearchRateOptions
        {
            Client = new ScimSearchRateBudget(10, 5, TimeSpan.FromSeconds(1)) { InitialCredit = initialCredit },
        };

        // Act
        var error = Record.Exception(() => services.AddScimSearchRate(options));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    // WHY: -1 ms is Timeout.InfiniteTimeSpan, which must not open an endless wait.
    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(-1000)]
    [InlineData(uint.MaxValue)]
    public void AddScimSearchRate_MaximumWaitNotPositiveAndFinite_ThrowsInvalidOperation(
        long milliseconds
    )
    {
        // Arrange
        var services = new ServiceCollection();
        var options = new ScimSearchRateOptions
        {
            AllowWaiting = true,
            MaximumWait = TimeSpan.FromMilliseconds(milliseconds),
        };

        // Act
        var error = Record.Exception(() => services.AddScimSearchRate(options));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }
}
