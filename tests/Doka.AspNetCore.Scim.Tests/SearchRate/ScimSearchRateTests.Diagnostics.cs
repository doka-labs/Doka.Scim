using Doka.AspNetCore.Scim.Hosting;
using Doka.AspNetCore.Scim.Search;

namespace Doka.AspNetCore.Scim.Tests.SearchRate;

public sealed partial class ScimSearchRateTests
{
    private const string DefaultClientBudget = "Client budget: TokenBucket, capacity 10, 5 units per 00:00:01.";

    private const string DefaultAggregateBudget =
        "Installation budget: TokenBucket, capacity 100, 50 units per 00:00:01.";

    [Theory]
    [InlineData(ScimSearchRateAcquisition.Atomic, DefaultClientBudget + " " + DefaultAggregateBudget)]
    [InlineData(ScimSearchRateAcquisition.ClientFirst, DefaultClientBudget + " " + DefaultAggregateBudget)]
    [InlineData(ScimSearchRateAcquisition.InstallationFirst, DefaultClientBudget + " " + DefaultAggregateBudget)]
    [InlineData(ScimSearchRateAcquisition.ClientOnly, DefaultClientBudget)]
    [InlineData(ScimSearchRateAcquisition.InstallationOnly, DefaultAggregateBudget)]
    public async Task InspectAsync_EachAcquisitionMode_NamesTheModeItsScopeAndItsBudgets(
        ScimSearchRateAcquisition mode,
        string budgets
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await StartAsync(
            new ScimSearchRateOptions
            {
                Installation = "directory",
                PolicyRevision = 3,
                Acquisition = mode,
            },
            cancellationToken);

        // Act
        var row = await InspectRateAsync(cancellationToken);

        // Assert
        Assert.Equal(ScimFeatureState.Active, row.State);
        Assert.Equal(
            $"Installation \"directory\", policy revision 3, acquisition {mode}, "
            + $"budgets shared by all instances. {budgets} Waiting is off.",
            row.Reason);
    }

    [Fact]
    public async Task InspectAsync_InstanceBudgetsWithWindowsAndWaiting_NamesTheInstanceTheAlgorithmsAndTheQueue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await StartAsync(
            new ScimSearchRateOptions
            {
                Instance = "one",
                InstanceBudgets = true,
                AllowWaiting = true,
                Client =
                    new ScimSearchRateBudget(4, 1, TimeSpan.FromSeconds(2))
                    {
                        Algorithm = ScimSearchRateAlgorithm.SlidingWindow,
                    },
                Aggregate = new ScimSearchRateBudget(9, 1, TimeSpan.FromSeconds(3))
                {
                    Algorithm = ScimSearchRateAlgorithm.FixedWindow,
                },
            },
            cancellationToken);

        // Act
        var row = await InspectRateAsync(cancellationToken);

        // Assert
        Assert.Equal(
            "Installation \"default\", policy revision 1, acquisition Atomic, budgets of instance \"one\". "
            + "Client budget: SlidingWindow, 4 units per 00:00:02 in 4 segments. "
            + "Installation budget: FixedWindow, 9 units per 00:00:03. "
            + "Queue of instance \"one\": 50 positions, at most 00:00:01, oldest first.",
            row.Reason);
    }

    [Fact]
    public async Task InspectAsync_GatewayAdmission_NamesTheGatewayInsteadOfBudgets()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await StartAsync(
            new ScimSearchRateOptions { GatewayAdmission = (_, _, _) => Task.FromResult(true) },
            cancellationToken);

        // Act
        var row = await InspectRateAsync(cancellationToken);

        // Assert
        Assert.Equal(
            "The host's gateway policy admits every search; the provider charges no search budget of its own.",
            row.Reason);
    }

    private async Task<ScimFeatureDiagnostic> InspectRateAsync(
        CancellationToken cancellationToken
    )
    {
        var principal = new ClaimsPrincipal(
            new ClaimsIdentity([new Claim(ClaimTypes.Name, "a"), .. ScimTestTokens.Valid()], "test"));

        var rows = await ScimSearchHosting.InspectAsync(
            _apps[^1].Services,
            principal,
            new ScimResourceCatalog([ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group]),
            cancellationToken);

        return Assert.Single(rows, row => row.Feature == "search.rate");
    }
}
