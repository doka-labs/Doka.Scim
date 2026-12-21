using Doka.AspNetCore.Scim.Tests.Admission;
using Doka.Scim.Protocol.Admission;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string QueuedUser = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"queued"}
        """;

    [Fact]
    public async Task PostUser_QueueStayOutlastsThePreferredWait_Returns202WithoutANewCompletionWait()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new RequestClock();
        var probe = await RestartWithQueueAsync(clock, TimeSpan.FromMinutes(1), cancellationToken);
        _authority.CanRun = true;
        var holder = await probe.Budget.EnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Act
        var sending = SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(QueuedUser)
            {
                Async = true,
                Wait = 5,
            },
            cancellationToken);

        await ScimAdmissionProbe.ReachedAsync(probe.QueuedAsync(cancellationToken), sending);
        clock.Advance(TimeSpan.FromSeconds(6));
        holder.Dispose();
        using var response = await sending;
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        var accepted = await CountAsyncOperationsAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Single(response.Headers.GetValues("Set-Txn"));
        Assert.Equal("respond-async", Assert.Single(response.Headers.GetValues("Preference-Applied")));
        Assert.DoesNotContain("queued", text, StringComparison.Ordinal);
        Assert.Equal(1, accepted);
    }

    [Fact]
    public async Task PostUser_QueueStayEndsWithinThePreferredWait_ReturnsTheCompletedResult()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new RequestClock();
        var probe = await RestartWithQueueAsync(clock, TimeSpan.FromMinutes(1), cancellationToken);
        _authority.CanRun = true;
        var holder = await probe.Budget.EnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Act
        var sending = SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(QueuedUser)
            {
                Async = true,
                Wait = 5,
            },
            cancellationToken);

        await ScimAdmissionProbe.ReachedAsync(probe.QueuedAsync(cancellationToken), sending);
        clock.Advance(TimeSpan.FromSeconds(4));
        holder.Dispose();
        using var response = await sending;
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        var accepted = await CountAsyncOperationsAsync(cancellationToken);

        // Assert
        using var user = JsonDocument.Parse(text);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Txn"));
        Assert.Equal(
            "queued",
            user
                .RootElement
                .GetProperty("userName")
                .GetString());

        Assert.Equal(1, accepted);
    }

    [Fact]
    public async Task PostUser_QueueWaitExpiresWithinThePreferredWait_Returns503WithoutAcceptance()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new RequestClock();
        var probe = await RestartWithQueueAsync(clock, null, cancellationToken);
        _authority.CanRun = true;
        var holder = await probe.Budget.EnterAsync(ScimAdmissionUse.Request, cancellationToken);

        // Act
        var sending = SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(QueuedUser)
            {
                Async = true,
                Wait = 5,
            },
            cancellationToken);

        await ScimAdmissionProbe.ReachedAsync(probe.QueuedAsync(cancellationToken), sending);
        clock.Advance(TimeSpan.FromSeconds(1));
        holder.Dispose();
        using var response = await sending;
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        var accepted = await CountAsyncOperationsAsync(cancellationToken);
        int users;
        await using (var scope = App.Services.CreateAsyncScope())
        {
            users = await scope
                .ServiceProvider
                .GetRequiredService<Host>()
                .Set<ScimUser>()
                .CountAsync(cancellationToken);
        }

        // Assert
        using var error = JsonDocument.Parse(text);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.False(response.Headers.Contains("Retry-After"));
        Assert.False(response.Headers.Contains("Set-Txn"));
        Assert.False(response.Headers.Contains("Preference-Applied"));
        Assert.Equal(
            "503",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "The configured SCIM operation capacity is occupied.",
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
        Assert.Equal(0, accepted);
        Assert.Equal(0, users);
    }

    /// <summary>Restarts the host with one permit and a bounded queue on the clock that receives the request.</summary>
    private async Task<ScimAdmissionProbe> RestartWithQueueAsync(
        RequestClock clock,
        TimeSpan? maximumWait,
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        var probe = new ScimAdmissionProbe(
            maximumWait is { } wait
                ? new ScimAdmissionOptions
                {
                    Capacity = 1,
                    AllowWaiting = true,
                    MaximumWait = wait,
                }
                : new ScimAdmissionOptions
                {
                    Capacity = 1,
                    AllowWaiting = true,
                },
            clock);

        await StartAsync(
            new AsyncHostOptions
            {
                Clock = clock,
                Configure = builder => builder.Services.AddSingleton<IScimAdmissionCoordinator>(probe),
            },
            cancellationToken);

        return probe;
    }

    private async Task<int> CountAsyncOperationsAsync(
        CancellationToken cancellationToken
    )
    {
        await using var scope = App.Services.CreateAsyncScope();

        return await scope
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimAsyncOperation>()
            .CountAsync(cancellationToken);
    }
}
