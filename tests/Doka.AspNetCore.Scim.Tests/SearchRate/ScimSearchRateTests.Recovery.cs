using Doka.AspNetCore.Scim.Search;
using Doka.Scim.Protocol.Admission;
using Microsoft.Data.Sqlite;

namespace Doka.AspNetCore.Scim.Tests.SearchRate;

public sealed partial class ScimSearchRateTests
{
    [Fact]
    public async Task Search_DamagedCursorUnderAWeightedPartialStart_Returns400()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(WeightedPartialStart(), cancellationToken);

        // Act
        var reply = await GetAsync(client, "Users?cursor=damaged", "a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
    }

    [Fact]
    public async Task Search_RestartedHostAfterAFailedWeightedRequest_Returns429WithoutRefilledQuota()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(WeightedPartialStart(), cancellationToken);
        await GetAsync(client, "Users?cursor=damaged", "a", cancellationToken);
        var restarted = await StartAsync(WeightedPartialStart(), cancellationToken);

        // Act
        var reply = await GetAsync(restarted, Groups, "b", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Fact]
    public async Task Search_RestartedHostAfterTheWeightIsEarnedAgain_Returns200()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(WeightedPartialStart(), cancellationToken);
        await GetAsync(client, "Users?cursor=damaged", "a", cancellationToken);
        var restarted = await StartAsync(WeightedPartialStart(), cancellationToken);
        await GetAsync(restarted, Groups, "b", cancellationToken);
        _time.Advance(TimeSpan.FromSeconds(2));

        // Act
        var reply = await GetAsync(restarted, Groups, "b", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task Search_ClientOnTheFirstInstanceWithInstanceBudgets_Returns200()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var one = await StartAsync(InstanceBudget("one"), cancellationToken);
        await StartAsync(InstanceBudget("two"), cancellationToken);

        // Act
        var reply = await GetAsync(one, Users, "a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task Search_SameClientOnTheSecondInstanceAfterSpendingTheFirstInstanceBudget_Returns200()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var one = await StartAsync(InstanceBudget("one"), cancellationToken);
        var two = await StartAsync(InstanceBudget("two"), cancellationToken);
        await GetAsync(one, Users, "a", cancellationToken);

        // Act
        var reply = await GetAsync(two, Users, "a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task Search_RestartedInstanceAfterItsBudgetWasSpent_Returns429()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await SpendBothInstanceBudgetsAsync(cancellationToken);
        var again = await StartAsync(InstanceBudget("one"), cancellationToken);

        // Act
        var reply = await GetAsync(again, Users, "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Fact]
    public async Task Search_HostWithNewerPolicyRevisionAndLargerBudget_Returns429WithoutBonusCredit()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await SpendBothInstanceBudgetsAsync(cancellationToken);
        var again = await StartAsync(InstanceBudget("one"), cancellationToken);
        await GetAsync(again, Users, "a", cancellationToken);
        var revised = await StartAsync(RevisedInstanceBudget(), cancellationToken);

        // Act
        var reply = await GetAsync(revised, Users, "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Fact]
    public async Task Search_HostStillOnTheOlderPolicyRevision_Returns503()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var one = await SpendBothInstanceBudgetsAsync(cancellationToken);
        var again = await StartAsync(InstanceBudget("one"), cancellationToken);
        await GetAsync(again, Users, "a", cancellationToken);
        var revised = await StartAsync(RevisedInstanceBudget(), cancellationToken);
        await GetAsync(revised, Users, "a", cancellationToken);

        // Act
        var reply = await GetAsync(one, Users, "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.ServiceUnavailable, reply);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Search_AdmissionRefusesBeforeTheWorkStarts_Returns503(
        bool correction
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var work = new AdmissionFailure { Refuse = true };
        var client = await StartCorrectingHostAsync(work, correction, cancellationToken);

        // Act
        var reply = await GetAsync(client, Users, "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.ServiceUnavailable, reply);
    }

    [Fact]
    public async Task Search_ProvenPreWorkFailureWasCorrected_Returns200FromTheRestoredCharge()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var work = new AdmissionFailure { Refuse = true };
        var client = await StartCorrectingHostAsync(work, true, cancellationToken);
        await GetAsync(client, Users, "a", cancellationToken);
        work.Refuse = false;

        // Act
        var reply = await GetAsync(client, Users, "a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task Search_PreWorkFailureWasNotCorrected_Returns429BecauseTheChargeStands()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var work = new AdmissionFailure { Refuse = true };
        var client = await StartCorrectingHostAsync(work, false, cancellationToken);
        await GetAsync(client, Users, "a", cancellationToken);
        work.Refuse = false;

        // Act
        var reply = await GetAsync(client, Users, "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Search_ThirdRequestAfterAPreWorkFailure_Returns429BecauseACorrectionAppliesOnce(
        bool correction
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var work = new AdmissionFailure { Refuse = true };
        var client = await StartCorrectingHostAsync(work, correction, cancellationToken);
        await GetAsync(client, Users, "a", cancellationToken);
        work.Refuse = false;
        await GetAsync(client, Users, "a", cancellationToken);

        // Act
        var reply = await GetAsync(client, Users, "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Fact]
    public async Task Search_FirstRequestUnderAnHourlyClientBudget_Returns200()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(OneClientUnitPerHour(), cancellationToken);

        // Act
        var reply = await GetAsync(host, Users, "a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task Search_PreviouslyUsedBudgetRowsAreMissing_Returns503InsteadOfASecondInitialReserve()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var host = await StartAsync(OneClientUnitPerHour(), cancellationToken);
        await GetAsync(host, Users, "a", cancellationToken);
        await using var db = new SqliteConnection("Data Source=" + _db + ";Pooling=False");
        await db.OpenAsync(cancellationToken);
        await using var command = db.CreateCommand();
        command.CommandText = """DELETE FROM Rate_ScimSearchRateState WHERE Payload LIKE '%"Budget"%'""";
        var deleted = await command.ExecuteNonQueryAsync(cancellationToken);

        // Act
        var reply = await GetAsync(host, Users, "a", cancellationToken);

        // Assert
        Assert.Equal(2, deleted);
        AssertRejected(HttpStatusCode.ServiceUnavailable, reply);
    }

    private static ScimSearchRateOptions WeightedPartialStart() => new()
    {
        Acquisition = ScimSearchRateAcquisition.InstallationOnly,
        Aggregate = new ScimSearchRateBudget(5, 1, TimeSpan.FromSeconds(1)) { InitialCredit = 2 },
        MaximumWeight = 2,
        Weight = (_, _) => 2,
    };

    private static ScimSearchRateOptions InstanceBudget(
        string instance
    ) => new()
    {
        InstanceBudgets = true,
        Instance = instance,
        Acquisition = ScimSearchRateAcquisition.ClientOnly,
        Client = new ScimSearchRateBudget(1, 1, TimeSpan.FromSeconds(1)),
    };

    private static ScimSearchRateOptions RevisedInstanceBudget() => InstanceBudget("one") with
    {
        PolicyRevision = 2,
        Client = new ScimSearchRateBudget(3, 1, TimeSpan.FromSeconds(1)),
    };

    private static ScimSearchRateOptions OneClientUnitPerHour() => new()
    {
        Client = new ScimSearchRateBudget(1, 1, TimeSpan.FromHours(1)),
    };

    private async Task<HttpClient> SpendBothInstanceBudgetsAsync(
        CancellationToken cancellationToken
    )
    {
        var one = await StartAsync(InstanceBudget("one"), cancellationToken);
        var two = await StartAsync(InstanceBudget("two"), cancellationToken);
        await GetAsync(one, Users, "a", cancellationToken);
        await GetAsync(two, Users, "a", cancellationToken);

        return one;
    }

    private Task<HttpClient> StartCorrectingHostAsync(
        AdmissionFailure work,
        bool correction,
        CancellationToken cancellationToken
    )
    {
        var authorized = 0;
        var options = new ScimSearchRateOptions
        {
            Acquisition = ScimSearchRateAcquisition.ClientOnly,
            Client = new ScimSearchRateBudget(1, 1, TimeSpan.FromDays(1)),
            CorrectBeforeExecution = (_, error)
                => correction && error is ProvenCapacityFailure && Interlocked.Increment(ref authorized) == 1,
        };

        return StartAsync(
            options,
            services => services.AddSingleton<IScimAdmissionCoordinator>(work),
            cancellationToken);
    }
}
