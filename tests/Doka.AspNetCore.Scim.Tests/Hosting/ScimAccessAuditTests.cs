using System.Threading.Channels;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed class ScimAccessAuditTests
{
    [Fact]
    public async Task Get_ClientAbortsDuringTheOperation_RecordsClientAbortedWithoutAStatusOrEffect()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var audit = new Audit();
        var policy = new ScimProviderTestPolicy
        {
            ConfigureServices = services => services.AddSingleton<IScimAccessAudit>(audit),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var asked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        policy.BeforeResolve = async (_, token) =>
        {
            asked.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
        };

        using var abort = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        // Act
        var sending = host.SendAsync(HttpMethod.Get, "/Users/unknown", abort.Token);
        await asked.Task.WaitAsync(cancellationToken);
        await abort.CancelAsync();
        var error = await Record.ExceptionAsync(() => sending);

        // Assert
        Assert.IsType<OperationCanceledException>(error, exactMatch: false);
        var observation = await audit.Events.Reader.ReadAsync(cancellationToken);
        Assert.Equal("ClientAborted", observation.Outcome);
        Assert.Null(observation.HttpStatus);
        Assert.Null(observation.ResourceEffect);
    }

    [Fact]
    public async Task Post_AuditConsumerFails_LogsOnlyTheCorrelation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var log = new ScimTestLog();
        var audit = new Audit { Fails = true };
        var policy = new ScimProviderTestPolicy
        {
            Log = log,
            ConfigureServices = services => services.AddSingleton<IScimAccessAudit>(audit),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        await host.CreateUserAsync("subject", cancellationToken);
        await log.WaitForAsync(1600, cancellationToken);

        // Assert
        var correlation = (await audit.Events.Reader.ReadAsync(cancellationToken)).CorrelationId;
        var entry = Assert.Single(log.Entries, entry => entry.EventId == 1600);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.Equal($"Access audit failed for SCIM correlation {correlation}.", entry.Message);
    }

    private sealed class Audit : IScimAccessAudit
    {
        internal Channel<ScimAccessObservation> Events { get; } = Channel.CreateUnbounded<ScimAccessObservation>();

        internal bool Fails { get; init; }

        public async Task RecordAsync(
            ScimAccessObservation observation,
            CancellationToken cancellationToken
        )
        {
            await Events.Writer.WriteAsync(observation, cancellationToken);
            if (Fails)
            {
                throw new InvalidOperationException("Audit store unavailable for subject.");
            }
        }
    }
}
