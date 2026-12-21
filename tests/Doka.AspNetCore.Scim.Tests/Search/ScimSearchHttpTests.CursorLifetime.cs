using System.Text.Json.Nodes;

namespace Doka.AspNetCore.Scim.Tests.Search;

/// <summary>
/// Cases on cursor lifetimes at tick precision and at the end of the representable time.
/// </summary>
public sealed partial class ScimSearchHttpTests
{
    [Fact]
    public void ScimSearchOptions_CursorLifetimeOfTheMaximumTimeSpan_Throws()
    {
        // Arrange
        var lifetime = TimeSpan.MaxValue;

        // Act
        var error = Record.Exception(() => new ScimSearchOptions { CursorLifetime = lifetime });

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
    }

    [Fact]
    public async Task List_LifetimeBeyondTheLastRepresentableInstant_Returns503WithoutScimTypeOrNewState()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new CursorClock { Now = DateTimeOffset.UnixEpoch.AddTicks(3) };
        await using var host = await StartLifetimeHostAsync(clock, cancellationToken);
        await host.PageAsync("Users?count=3", "reference", cancellationToken);
        var existing = await host.ReadCursorKeysAsync(cancellationToken);
        host.App.Services.GetRequiredService<FixturePolicies>()
            .UserLifetime = DateTimeOffset.MaxValue - clock.Now + TimeSpan.FromTicks(1);

        // Act
        var reply = await host.ReplyAsync("Users?count=1", "reference", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.ServiceUnavailable, reply.Status);
        Assert.False(reply.Body.ContainsKey("scimType"));
        Assert.Equal(existing, await host.ReadCursorKeysAsync(cancellationToken));
    }

    [Theory]
    [InlineData(7L)]
    [InlineData((int.MaxValue + 1L) * TimeSpan.TicksPerSecond + 9)]
    public async Task List_CursorLifetimeInTicks_StoresTheExactExpiry(
        long ticks
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new CursorClock { Now = DateTimeOffset.UnixEpoch.AddTicks(3) };
        await using var host = await StartLifetimeHostAsync(clock, cancellationToken);
        host.App.Services.GetRequiredService<FixturePolicies>()
            .UserLifetime = TimeSpan.FromTicks(ticks);

        // Act
        await host.PageAsync("Users?count=1", "reference", cancellationToken);

        // Assert
        Assert.Contains(
            clock.Now.AddTicks(ticks)
                .UtcTicks,
            await host.ReadCursorExpiriesAsync(cancellationToken));
    }

    [Theory]
    [InlineData(7L)]
    [InlineData((int.MaxValue + 1L) * TimeSpan.TicksPerSecond + 9)]
    public async Task List_ContinuationOneTickBeforeTheExpiry_ReturnsThePage(
        long ticks
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new CursorClock { Now = DateTimeOffset.UnixEpoch.AddTicks(3) };
        await using var host = await StartLifetimeHostAsync(clock, cancellationToken);
        var issued = await host.IssueWithLifetimeAsync(clock, ticks, cancellationToken);
        clock.Now = issued.Expires.AddTicks(-1);

        // Act
        var reply = await host.ReplyAsync("Users?count=1&cursor=" + issued.Token, "reference", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }

    [Theory]
    [InlineData(7L)]
    [InlineData((int.MaxValue + 1L) * TimeSpan.TicksPerSecond + 9)]
    public async Task List_ContinuationAtTheExpiry_IsRejectedAsExpiredCursor(
        long ticks
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new CursorClock { Now = DateTimeOffset.UnixEpoch.AddTicks(3) };
        await using var host = await StartLifetimeHostAsync(clock, cancellationToken);
        var issued = await host.IssueWithLifetimeAsync(clock, ticks, cancellationToken);
        clock.Now = issued.Expires;

        // Act
        var reply = await host.ReplyAsync("Users?count=1&cursor=" + issued.Token, "reference", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
        Assert.Equal("expiredCursor", reply.ScimType);
    }

    [Fact]
    public async Task ServiceProviderConfig_CursorExpiryBeyondTheLastRepresentableInstant_OmitsTheCursorTimeout()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new CursorClock { Now = DateTimeOffset.MaxValue.AddSeconds(-1) };
        await using var host = await StartLifetimeHostAsync(clock, cancellationToken);
        var policies = host.App.Services.GetRequiredService<FixturePolicies>();
        policies.UserLifetime = policies.GroupLifetime = TimeSpan.FromMinutes(15);

        // Act
        var reply = await host.ReplyAsync("ServiceProviderConfig", "cap-time", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        var pagination = Assert.IsType<JsonObject>(reply.Body["pagination"]);
        Assert.False(pagination.ContainsKey("cursorTimeout"));
    }

    /// <summary>Starts a host on the given clock with two users.</summary>
    private static async Task<ScimSearchHttpTests> StartLifetimeHostAsync(
        CursorClock clock,
        CancellationToken cancellationToken
    )
    {
        var host = new ScimSearchHttpTests();
        await host.StartAsync(new SearchHostOptions { Clock = clock }, cancellationToken);
        await host.CreateUsersAsync(cancellationToken, "one", "two");

        return host;
    }

    /// <summary>
    /// Issues a cursor under the lifetime, then lengthens the lifetime of later cursors to four hours.
    /// </summary>
    private async Task<LifetimeCursor> IssueWithLifetimeAsync(
        CursorClock clock,
        long ticks,
        CancellationToken cancellationToken
    )
    {
        var policies = App.Services.GetRequiredService<FixturePolicies>();
        policies.UserLifetime = TimeSpan.FromTicks(ticks);
        var expires = clock.Now.AddTicks(ticks);
        var token = CursorOf(await PageAsync("Users?count=1", "reference", cancellationToken), "nextCursor");
        policies.UserLifetime = TimeSpan.FromHours(4);

        return new LifetimeCursor(token, expires);
    }

    private async Task<List<string>> ReadCursorKeysAsync(
        CancellationToken cancellationToken
    )
    {
        await using var view = App.Services.CreateAsyncScope();

        return await view
            .ServiceProvider
            .GetRequiredService<HostContext>()
            .Set<ScimCursorReference>()
            .Select(row => EF.Property<string>(row, "StorageKey"))
            .OrderBy(key => key)
            .ToListAsync(cancellationToken);
    }

    private async Task<List<long>> ReadCursorExpiriesAsync(
        CancellationToken cancellationToken
    )
    {
        await using var view = App.Services.CreateAsyncScope();

        return await view
            .ServiceProvider
            .GetRequiredService<HostContext>()
            .Set<ScimCursorReference>()
            .Select(row => EF.Property<long>(row, "ExpiresUtcTicks"))
            .ToListAsync(cancellationToken);
    }

    /// <summary>A cursor and the instant it expires.</summary>
    private sealed record LifetimeCursor(
        string Token,
        DateTimeOffset Expires
    );
}
