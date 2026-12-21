using Doka.AspNetCore.Scim.Search;
using Microsoft.Data.Sqlite;

namespace Doka.AspNetCore.Scim.Tests.SearchRate;

public sealed partial class ScimSearchRateTests
{
    private const string Literal = "synthetic-admission-fixture";
    private const string Atom = "password eq \"" + Literal + "\"";
    private const string Twice = Atom + " and not (" + Atom + ")";

    [Fact]
    public async Task Search_PasswordComparisonByAnActorWithoutThePermission_Returns403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var journey = await StartCandidateJourneyAsync(cancellationToken);

        // Act
        var reply = await journey.DeniedActorAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, reply.Status);
    }

    [Fact]
    public async Task Search_PasswordComparisonInAQueryString_Returns403EvenForAPermittedActor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var journey = await StartCandidateJourneyAsync(cancellationToken);
        await journey.ReplayAsync(1, cancellationToken);

        // Act
        var reply = await journey.QueryStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, reply.Status);
    }

    [Fact]
    public async Task Search_RepeatedPasswordAtomWithinTheCandidateBudget_Returns503AfterAdmission()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var journey = await StartCandidateJourneyAsync(cancellationToken);
        await journey.ReplayAsync(2, cancellationToken);

        // Act
        var reply = await journey.RepeatedAtomAsync(cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.ServiceUnavailable, reply);
    }

    [Fact]
    public async Task Search_RepeatedPasswordAtomOnAnotherHostBeyondTheSharedCandidateBudget_Returns429()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var journey = await StartCandidateJourneyAsync(cancellationToken);
        await journey.ReplayAsync(3, cancellationToken);

        // Act
        var reply = await journey.RotatedRepeatedAtomAsync(cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Fact]
    public async Task SearchAsync_SinglePasswordAtomWithinTheSharedCandidateBudget_Throws503AfterAdmission()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var journey = await StartCandidateJourneyAsync(cancellationToken);
        await journey.ReplayAsync(4, cancellationToken);
        var parsed = ScimFilterParser.TryParse(Atom, out _, out _);

        // Act
        var error = await journey.LocalAsync(cancellationToken);

        // Assert
        Assert.True(parsed);
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Fact]
    public async Task SearchAsync_SinglePasswordAtomBeyondTheSharedCandidateBudget_Throws429()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var journey = await StartCandidateJourneyAsync(cancellationToken);
        await journey.ReplayAsync(5, cancellationToken);

        // Act
        var error = await journey.LocalAsync(cancellationToken);

        // Assert
        Assert.Equal(
            429,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Fact]
    public async Task Search_PlainSearchAfterDeniedPasswordComparisons_Returns200FromTheRemainingSearchBudget()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var journey = await StartCandidateJourneyAsync(cancellationToken);
        await journey.ReplayAsync(6, cancellationToken);

        // Act
        var reply = await journey.PlainAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Fact]
    public async Task Search_SecondPlainSearchAfterTheAdmittedPasswordComparison_Returns429()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var journey = await StartCandidateJourneyAsync(cancellationToken);
        await journey.ReplayAsync(7, cancellationToken);

        // Act
        var reply = await journey.PlainAsync(cancellationToken);

        // Assert
        AssertRejected(HttpStatusCode.TooManyRequests, reply);
    }

    [Fact]
    public async Task Search_PasswordComparisonsAcrossHttpAndLocalSearch_StoreNoPasswordLiteral()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var journey = await StartCandidateJourneyAsync(cancellationToken);

        // Act
        await journey.ReplayAsync(8, cancellationToken);
        List<string> payloads = [];
        await using var connection = new SqliteConnection("Data Source=" + _db + ";Pooling=False");
        await connection.OpenAsync(cancellationToken);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT Payload FROM Rate_ScimSearchRateState";
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            payloads.Add(reader.GetString(0));
        }

        // Assert
        Assert.NotEmpty(payloads);
        Assert.All(payloads, payload => Assert.DoesNotContain(Literal, payload, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Search_PasswordComparisonsAcrossHttpAndLocalSearch_LogEachAdmissionWithoutTheLiteral()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var journey = await StartCandidateJourneyAsync(cancellationToken);

        // Act
        await journey.ReplayAsync(8, cancellationToken);

        // Assert
        Assert.Equal(6, journey.Evidence.Entries.Count);
        Assert.Contains(
            journey.Evidence.Entries,
            entry => entry.Contains("occurrences 2 status 200", StringComparison.Ordinal));

        Assert.Contains(
            journey.Evidence.Entries,
            entry => entry.Contains("actor b occurrences 1 status 403", StringComparison.Ordinal));

        Assert.Contains(
            journey.Evidence.Entries,
            entry => entry.Contains("occurrences 2 status 429", StringComparison.Ordinal));

        Assert.All(journey.Evidence.Entries, entry => Assert.DoesNotContain(Literal, entry, StringComparison.Ordinal));
    }

    private async Task<CandidateJourney> StartCandidateJourneyAsync(
        CancellationToken cancellationToken
    )
    {
        var options = new ScimSearchRateOptions
        {
            CanComparePassword = scope => scope.ActorId == "a",
            CandidateClient = new ScimSearchRateBudget(3, 1, TimeSpan.FromMinutes(1)),
            CandidateAggregate = new ScimSearchRateBudget(3, 1, TimeSpan.FromMinutes(1)),
            Client = new ScimSearchRateBudget(2, 1, TimeSpan.FromHours(1)),
        };

        var evidence = new AdmissionLog();
        var client = await StartAsync(
            options,
            services => services.AddSingleton<ILoggerProvider>(evidence),
            cancellationToken);

        var second = await StartAsync(
            options,
            services => services.AddSingleton<ILoggerProvider>(evidence),
            cancellationToken);

        return new CandidateJourney(client, second, _apps[1].Services, evidence);
    }

    // WHY: The steps are the requests of one candidate-quota journey across two hosts and the local search in their
    // original order; a test replays the steps that precede its own action.
    private sealed class CandidateJourney
    {
        private readonly HttpClient _client;
        private readonly HttpClient _second;
        private readonly IServiceProvider _secondServices;

        internal CandidateJourney(
            HttpClient client,
            HttpClient second,
            IServiceProvider secondServices,
            AdmissionLog evidence
        )
        {
            _client = client;
            _second = second;
            _secondServices = secondServices;
            Evidence = evidence;
        }

        internal AdmissionLog Evidence { get; }

        internal Task<Reply> DeniedActorAsync(
            CancellationToken cancellationToken
        ) => PostAsync(_client, "Users/.search", "b", PasswordSearch(Atom), cancellationToken);

        internal Task<Reply> QueryStringAsync(
            CancellationToken cancellationToken
        ) => GetAsync(_client, "Users?filter=" + Uri.EscapeDataString(Atom), "a", cancellationToken);

        internal Task<Reply> RepeatedAtomAsync(
            CancellationToken cancellationToken
        ) => PostAsync(_client, "Users/.search?startIndex=1", "a", PasswordSearch(Twice), cancellationToken);

        internal Task<Reply> RotatedRepeatedAtomAsync(
            CancellationToken cancellationToken
        ) => PostAsync(_second, "Users/.search?cursor=", "a/rotated", PasswordSearch(Twice), cancellationToken);

        internal async Task<Exception?> LocalAsync(
            CancellationToken cancellationToken
        )
        {
            await using var di = _secondServices.CreateAsyncScope();
            var local = di.ServiceProvider.GetRequiredService<IScimIdentitySearch>();
            if (!ScimFilterParser.TryParse(Atom, out var filter, out _))
            {
                throw new InvalidOperationException("The journey filter does not parse.");
            }

            var request = LocalSearch("a", ScimIdentityResourceTypes.User, filter, (_, _) => true);

            return await Record.ExceptionAsync(() => local.SearchAsync(request, cancellationToken));
        }

        internal Task<Reply> PlainAsync(
            CancellationToken cancellationToken
        ) => GetAsync(_second, Groups, "a", cancellationToken);

        internal async Task ReplayAsync(
            int steps,
            CancellationToken cancellationToken
        )
        {
            Func<CancellationToken, Task>[] journey =
            [
                DeniedActorAsync, QueryStringAsync, RepeatedAtomAsync, RotatedRepeatedAtomAsync, LocalAsync,
                LocalAsync, PlainAsync, PlainAsync,
            ];

            foreach (var step in journey.Take(steps))
            {
                await step(cancellationToken);
            }
        }
    }
}
