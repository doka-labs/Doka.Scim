namespace Doka.AspNetCore.Scim.Tests.SearchRate;

public sealed partial class ScimSearchRateTests
{
    [Fact]
    public async Task Search_OneHundredPasswordOccurrencesUnderTheDefaultReserve_Returns400AfterAdmission()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(new ScimSearchRateOptions { CanComparePassword = _ => true }, cancellationToken);

        // Act
        var reply = await PostAsync(client, "Users/.search", "first", RepeatedPasswordSearch(100), cancellationToken);

        // Assert
        AssertUnsupported(reply);
    }

    [Fact]
    public async Task Search_OtherClientAfterTheDefaultPasswordReserveWasSpent_Returns429()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(new ScimSearchRateOptions { CanComparePassword = _ => true }, cancellationToken);
        await PostAsync(client, "Users/.search", "first", RepeatedPasswordSearch(100), cancellationToken);

        // Act
        var reply = await PostAsync(client, "Users/.search", "second", RepeatedPasswordSearch(1), cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Fact]
    public async Task Search_OneHundredPasswordOccurrencesOneMinuteAfterTheReserveWasSpent_Returns429()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(new ScimSearchRateOptions { CanComparePassword = _ => true }, cancellationToken);
        await PostAsync(client, "Users/.search", "first", RepeatedPasswordSearch(100), cancellationToken);
        await PostAsync(client, "Users/.search", "second", RepeatedPasswordSearch(1), cancellationToken);
        _time.Advance(TimeSpan.FromMinutes(1));

        // Act
        var reply = await PostAsync(client, "Users/.search", "first", RepeatedPasswordSearch(100), cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Fact]
    public async Task Search_OneHundredOccurrencesTenMinutesAfterTheReserveWasSpent_Returns400AfterAdmission()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(new ScimSearchRateOptions { CanComparePassword = _ => true }, cancellationToken);
        await PostAsync(client, "Users/.search", "first", RepeatedPasswordSearch(100), cancellationToken);
        await PostAsync(client, "Users/.search", "second", RepeatedPasswordSearch(1), cancellationToken);
        _time.Advance(TimeSpan.FromMinutes(1));
        await PostAsync(client, "Users/.search", "first", RepeatedPasswordSearch(100), cancellationToken);
        _time.Advance(TimeSpan.FromMinutes(9));

        // Act
        var reply = await PostAsync(
            client,
            "Users/.search",
            "first/rotated",
            RepeatedPasswordSearch(100),
            cancellationToken);

        // Assert
        AssertUnsupported(reply);
    }

    [Theory]
    [InlineData(ScimPasswordBudgetOrder.Atomic)]
    [InlineData(ScimPasswordBudgetOrder.CandidatesFirst)]
    [InlineData(ScimPasswordBudgetOrder.SearchFirst)]
    public async Task Search_PasswordComparisonWithinTheCandidateBudget_Returns400AfterAdmission(
        ScimPasswordBudgetOrder order
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(OneCandidateUnitAndTwoSearchUnits(order), cancellationToken);

        // Act
        var reply = await PostAsync(client, "Users/.search", "same", RawSampleSearch, cancellationToken);

        // Assert
        AssertUnsupported(reply);
    }

    [Theory]
    [InlineData(ScimPasswordBudgetOrder.Atomic)]
    [InlineData(ScimPasswordBudgetOrder.CandidatesFirst)]
    [InlineData(ScimPasswordBudgetOrder.SearchFirst)]
    public async Task Search_PasswordComparisonBeyondTheCandidateBudget_Returns429(
        ScimPasswordBudgetOrder order
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(OneCandidateUnitAndTwoSearchUnits(order), cancellationToken);
        await PostAsync(client, "Users/.search", "same", RawSampleSearch, cancellationToken);

        // Act
        var reply = await PostAsync(client, "Users/.search", "same", RawSampleSearch, cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Theory]
    [InlineData(ScimPasswordBudgetOrder.Atomic)]
    [InlineData(ScimPasswordBudgetOrder.CandidatesFirst)]
    public async Task Search_PlainSearchAfterACandidateDenialThatDidNotDebitSearch_Returns200(
        ScimPasswordBudgetOrder order
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(OneCandidateUnitAndTwoSearchUnits(order), cancellationToken);
        await PostAsync(client, "Users/.search", "same", RawSampleSearch, cancellationToken);
        await PostAsync(client, "Users/.search", "same", RawSampleSearch, cancellationToken);

        // Act
        var reply = await GetAsync(client, Users, "same", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task Search_PlainSearchAfterACandidateDenialOrderedSearchFirst_Returns429()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var client = await StartAsync(
            OneCandidateUnitAndTwoSearchUnits(ScimPasswordBudgetOrder.SearchFirst),
            cancellationToken);

        await PostAsync(client, "Users/.search", "same", RawSampleSearch, cancellationToken);
        await PostAsync(client, "Users/.search", "same", RawSampleSearch, cancellationToken);

        // Act
        var reply = await GetAsync(client, Users, "same", cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Fact]
    public async Task Search_CandidateCommitOutcomeUnknown_Returns503AfterASingleStorageCall()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var faults = new FaultSwitch();
        var replicas = await StartCandidateReplicasAsync(faults, cancellationToken);
        faults.Fail = true;
        faults.Ambiguous = true;

        // Act
        var reply = await PostAsync(replicas.First, "Users/.search", "a", TwoPasswords(), cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.ServiceUnavailable, reply);
        Assert.Equal(1, faults.Calls);
    }

    [Fact]
    public async Task Search_SixSimultaneousRequestsAfterAnUnknownCommit_AdmitsOnlyTheRemainingCandidateUnits()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var faults = new FaultSwitch();
        var replicas = await StartCandidateReplicasAsync(faults, cancellationToken);
        faults.Fail = true;
        faults.Ambiguous = true;
        await PostAsync(replicas.First, "Users/.search", "a", TwoPasswords(), cancellationToken);
        faults.Fail = false;

        // Act
        var replies = await Task.WhenAll(
            Enumerable
                .Range(0, 6)
                .Select(i => PostAsync(
                    i % 2 == 0
                        ? replicas.First
                        : replicas.Second,
                    "Users/.search",
                    "client" + i.ToString(CultureInfo.InvariantCulture),
                    TwoPasswords(),
                    cancellationToken)));

        // Assert
        var admitted = replies
            .Where(reply => reply.Status == HttpStatusCode.BadRequest)
            .ToArray();

        var exhausted = replies
            .Where(reply => reply.Status == HttpStatusCode.TooManyRequests)
            .ToArray();

        Assert.Equal(2, admitted.Length);
        Assert.Equal(4, exhausted.Length);
        Assert.All(admitted, AssertUnsupported);
        Assert.All(exhausted, reply => AssertRejected(HttpStatusCode.TooManyRequests, reply));
    }

    [Theory]
    [InlineData(ScimPasswordBudgetOrder.SearchFirst, HttpStatusCode.BadRequest)]
    [InlineData(ScimPasswordBudgetOrder.Atomic, HttpStatusCode.ServiceUnavailable)]
    [InlineData(ScimPasswordBudgetOrder.CandidatesFirst, HttpStatusCode.ServiceUnavailable)]
    public async Task Search_PasswordComparisonBehindAnAttestingGateway_AnswersUnsupportedOnlyWhenSearchIsDebitedFirst(
        ScimPasswordBudgetOrder order,
        HttpStatusCode expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var gateway = new GatewayCalls();
        var client = await StartAsync(GatewayWithOneCandidateUnit(order, gateway), cancellationToken);

        // Act
        var reply = await PostAsync(
            client,
            "Users/.search",
            "one",
            PasswordSearch("password eq \"sample\""),
            cancellationToken);

        // Assert
        Assert.Equal(expected, reply.Status);
    }

    [Theory]
    [InlineData(ScimPasswordBudgetOrder.SearchFirst, 2, HttpStatusCode.TooManyRequests)]
    [InlineData(ScimPasswordBudgetOrder.Atomic, 0, HttpStatusCode.ServiceUnavailable)]
    [InlineData(ScimPasswordBudgetOrder.CandidatesFirst, 0, HttpStatusCode.ServiceUnavailable)]
    public async Task Search_SecondComparisonBehindAnAttestingGateway_AsksTheGatewayOnlyWhenSearchIsDebitedFirst(
        ScimPasswordBudgetOrder order,
        int expectedCalls,
        HttpStatusCode exhausted
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var gateway = new GatewayCalls();
        var client = await StartAsync(GatewayWithOneCandidateUnit(order, gateway), cancellationToken);
        var body = PasswordSearch("password eq \"sample\"");
        await PostAsync(client, "Users/.search", "one", body, cancellationToken);

        // Act
        var reply = await PostAsync(client, "Users/.search", "one", body, cancellationToken);

        // Assert
        AssertRejected(exhausted, reply);
        Assert.Equal(expectedCalls, gateway.Count);
    }

    private static ScimSearchRateOptions OneCandidateUnitAndTwoSearchUnits(
        ScimPasswordBudgetOrder order
    ) => new()
    {
        CanComparePassword = _ => true,
        CandidateOrder = order,
        CandidateAggregate = new ScimSearchRateBudget(1, 1, TimeSpan.FromDays(1)),
        Client = new ScimSearchRateBudget(2, 1, TimeSpan.FromDays(1)),
    };

    private static ScimSearchRateOptions GatewayWithOneCandidateUnit(
        ScimPasswordBudgetOrder order,
        GatewayCalls gateway
    ) => new()
    {
        CanComparePassword = _ => true,
        CandidateOrder = order,
        CandidateAggregate = new ScimSearchRateBudget(1, 1, TimeSpan.FromDays(1)),
        GatewayAdmission = (_, _, _) =>
        {
            gateway.Record();
            return Task.FromResult(true);
        },
    };

    private static string RepeatedPasswordSearch(
        int occurrences
    ) => PasswordSearch(string.Join(" or ", Enumerable.Repeat(PasswordFilter, occurrences)));

    private static string TwoPasswords() => PasswordSearch("password eq \"a\" or password eq \"b\"");

    private async Task<(HttpClient First, HttpClient Second)> StartCandidateReplicasAsync(
        FaultSwitch faults,
        CancellationToken cancellationToken
    )
    {
        var policy = new ScimSearchRateOptions
        {
            CanComparePassword = _ => true,
            CandidateAggregate = new ScimSearchRateBudget(6, 1, TimeSpan.FromDays(1)),
        };

        var first = await StartAsync(policy, services => ReplaceStore(services, faults), cancellationToken);
        var second = await StartAsync(policy, cancellationToken);

        return (first, second);
    }

    private sealed class GatewayCalls
    {
        private int _count;
        internal int Count => Volatile.Read(ref _count);
        internal void Record() => Interlocked.Increment(ref _count);
    }
}
