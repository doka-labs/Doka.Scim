using Doka.AspNetCore.Scim.Search;

namespace Doka.AspNetCore.Scim.Tests.SearchRate;

public sealed partial class ScimSearchRateTests
{
    [Fact]
    public async Task Search_StorageFailsUnderAnEmergencyPolicy_Returns200FromTheEmergencyCredit()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var failover = await ArrangeFailoverAsync(FailoverStage.Started, cancellationToken);
        failover.Modes.Fail = true;

        // Act
        var reply = await GetAsync(failover.Host, Users, "a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task Search_EmergencyCreditSpent_Returns429()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var failover = await ArrangeFailoverAsync(FailoverStage.EmergencyCreditSpent, cancellationToken);

        // Act
        var reply = await GetAsync(failover.Host, Users, "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Fact]
    public async Task Search_RestartedHostBeforeRecoveryIsConfirmed_Returns429()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var failover = await ArrangeFailoverAsync(FailoverStage.EmergencyExhausted, cancellationToken);
        failover.Modes.Fail = false;
        var restarted = await StartAsync(
            failover.Config,
            services => ReplaceStore(services, failover.Modes),
            cancellationToken);

        // Act
        var reply = await GetAsync(restarted, Users, "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Fact]
    public async Task Search_RecoveryConfirmedAfterTheStorageReturned_Returns200FromTheRegularBudget()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var failover = await ArrangeFailoverAsync(FailoverStage.RestartRejected, cancellationToken);
        failover.Recovery.Value = true;

        // Act
        var reply = await GetAsync(failover.Host, Users, "a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task Search_StorageCommitOutcomeUnknown_Returns503WithoutEmergencyFallback()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var failover = await ArrangeFailoverAsync(FailoverStage.Recovered, cancellationToken);
        failover.Modes.Fail = true;
        failover.Modes.Ambiguous = true;

        // Act
        var reply = await GetAsync(failover.Host, Users, "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.ServiceUnavailable, reply);
    }

    [Fact]
    public async Task Search_StorageFailsAfterTheEmergencyPolicyExpired_Returns503()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var failover = await ArrangeFailoverAsync(FailoverStage.AmbiguousRejected, cancellationToken);
        failover.Modes.Ambiguous = false;
        _time.Advance(TimeSpan.FromSeconds(4));

        // Act
        var reply = await GetAsync(failover.Host, Users, "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.ServiceUnavailable, reply);
    }

    [Fact]
    public async Task Search_GatewayDoesNotAttestAdmission_Returns503WithoutUsingTheStorage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var modes = new FaultSwitch { Fail = true };
        var admitted = new Flag();
        var host = await StartGatewayHostAsync(modes, admitted, cancellationToken);

        // Act
        var reply = await GetAsync(host, Users, "a", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.ServiceUnavailable, reply);
        Assert.Equal(0, modes.Calls);
    }

    [Fact]
    public async Task Search_GatewayAttestsAdmission_Returns200WithoutASecondDebitInTheStorage()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var modes = new FaultSwitch { Fail = true };
        var admitted = new Flag();
        var host = await StartGatewayHostAsync(modes, admitted, cancellationToken);
        await GetAsync(host, Users, "a", cancellationToken);
        admitted.Value = true;

        // Act
        var reply = await PostAsync(host, "Groups/.search", "a", Search, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.Equal(0, modes.Calls);
    }

    private Task<HttpClient> StartGatewayHostAsync(
        FaultSwitch modes,
        Flag admitted,
        CancellationToken cancellationToken
    ) => StartAsync(
        new ScimSearchRateOptions { GatewayAdmission = (_, _, _) => Task.FromResult(admitted.Value) },
        services => ReplaceStore(services, modes),
        cancellationToken);

    // WHY: The stages are the steps of one failover journey in their original order; a test arranges the journey
    // up to the stage that precedes its own action.
    private async Task<Failover> ArrangeFailoverAsync(
        FailoverStage stage,
        CancellationToken cancellationToken
    )
    {
        var modes = new FaultSwitch();
        await StartAsync(new ScimSearchRateOptions(), null, true, false, cancellationToken);
        var backup = _apps[^1]
            .Services
            .GetRequiredService<IScimSearchRateStorage>();

        var recovery = new Flag();
        var budget = new ScimSearchRateBudget(2, 1, TimeSpan.FromSeconds(1));
        var limited = new ScimSearchRateBudget(1, 1, TimeSpan.FromSeconds(1)) { InitialCredit = 1 };
        var config = new ScimSearchRateOptions
        {
            Instance = "one",
            Client = budget,
            Aggregate = budget,
            Emergency = new ScimSearchRateEmergency(
                "fault-v1",
                limited,
                limited,
                _time
                    .GetUtcNow()
                    .AddSeconds(3),
                _ => backup,
                (_, _) => Task.FromResult(recovery.Value)),
        };

        var host = await StartAsync(config, services => ReplaceStore(services, modes), cancellationToken);
        var failover = new Failover(host, config, modes, recovery);
        if (stage >= FailoverStage.EmergencyCreditSpent)
        {
            modes.Fail = true;
            await GetAsync(host, Users, "a", cancellationToken);
        }

        if (stage >= FailoverStage.EmergencyExhausted)
        {
            await GetAsync(host, Users, "a", cancellationToken);
        }

        if (stage >= FailoverStage.RestartRejected)
        {
            modes.Fail = false;
            var restarted = await StartAsync(config, services => ReplaceStore(services, modes), cancellationToken);
            await GetAsync(restarted, Users, "a", cancellationToken);
        }

        if (stage >= FailoverStage.Recovered)
        {
            recovery.Value = true;
            await GetAsync(host, Users, "a", cancellationToken);
        }

        if (stage >= FailoverStage.AmbiguousRejected)
        {
            modes.Fail = true;
            modes.Ambiguous = true;
            await GetAsync(host, Users, "a", cancellationToken);
        }

        return failover;
    }

    private enum FailoverStage
    {
        Started,
        EmergencyCreditSpent,
        EmergencyExhausted,
        RestartRejected,
        Recovered,
        AmbiguousRejected,
    }

    private sealed record Failover(
        HttpClient Host,
        ScimSearchRateOptions Config,
        FaultSwitch Modes,
        Flag Recovery
    );
}
