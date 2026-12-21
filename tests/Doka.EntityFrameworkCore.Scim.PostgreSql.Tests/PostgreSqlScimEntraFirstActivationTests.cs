namespace Doka.EntityFrameworkCore.Scim.PostgreSql.Tests;

/// <summary>
/// PostgreSQL lets the first activation of an inventory pass a pending write, because there is no coordination
/// row yet a transaction could wait for. The shared case commits the activation first; this case lets the write
/// continue first, while the activation has checked the inventory and not committed.
/// </summary>
public sealed class PostgreSqlScimEntraFirstActivationTests
{
    private readonly PostgreSqlServer _server;

    public PostgreSqlScimEntraFirstActivationTests(
        PostgreSqlServer server
    )
    {
        _server = server;
    }

    [Fact]
    public async Task ChangeAsync_CreateContinuingBeforeTheFirstActivation_ActivationWinsAndRejectsTheCreate()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _server.CreateAsync(0, 0, cancellationToken);

        // WHY: The callback runs while the host is alive, and the host is disposed before database.
        // ReSharper disable once AccessToDisposedClosure
        await using var host = await ScimEntraRuleHost.StartAsync(
            options => database.UseHost(options),
            cancellationToken);

        var inventory = await ScimEntraRaceInventory.SeedAsync(host, cancellationToken);
        var admin = ScimEntraRuleHost.Admin(ScimEntraRaceInventory.Source);
        var pending = host.Arm(ScimEntraRuleHost.SavesResource);

        // WHY: The task ends before the host is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var held = Task.Run(
            () => inventory.WriteAsync(host, ScimEntraRaceInventory.Create, cancellationToken),
            cancellationToken);

        await ScimEntraRuleHost.ReachedAsync(pending.Reached, held, cancellationToken);
        var decided = host.Arm(ScimEntraRuleHost.SavesBinding);

        // WHY: The task ends before the host is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var activation = Task.Run(
            () => host.ChangeAsync(admin, "entra", 0, true, cancellationToken),
            cancellationToken);

        await ScimEntraRuleHost.ReachedAsync(decided.Reached, activation, cancellationToken);

        // Act
        pending.Release();
        await ScimEntraRuleHost.ReachedAsync(decided.Contended, held, cancellationToken);
        decided.Release();
        var change = await activation;
        var write = await held;

        // Assert
        Assert.Equal((true, 1), (change.Accepted, change.Revision));
        Assert.Empty(change.Conflicts);
        Assert.Equal(
            ScimEntraRuleHost.Conflict(ScimEntraRaceInventory.Detail(ScimEntraRaceInventory.Create)),
            ScimEntraRuleHost.ErrorOf(write));

        Assert.Equal((true, 1), await host.StateAsync(ScimEntraRaceInventory.Source, "entra", cancellationToken));
    }

    [Theory]
    [InlineData(ScimEntraRaceInventory.Rename)]
    [InlineData(ScimEntraRaceInventory.Emails)]
    public async Task ChangeAsync_ConflictingWriteContinuingBeforeTheFirstActivation_ActivationWinsAndTheWriteIsBusy(
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _server.CreateAsync(0, 0, cancellationToken);

        // WHY: The callback runs while the host is alive, and the host is disposed before database.
        // ReSharper disable once AccessToDisposedClosure
        await using var host = await ScimEntraRuleHost.StartAsync(
            options => database.UseHost(options),
            cancellationToken);

        var inventory = await ScimEntraRaceInventory.SeedAsync(host, cancellationToken);
        var admin = ScimEntraRuleHost.Admin(ScimEntraRaceInventory.Source);
        var pending = host.Arm(ScimEntraRuleHost.SavesResource);

        // WHY: The task ends before the host is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var held = Task.Run(() => inventory.WriteAsync(host, operation, cancellationToken), cancellationToken);
        await ScimEntraRuleHost.ReachedAsync(pending.Reached, held, cancellationToken);
        var decided = host.Arm(ScimEntraRuleHost.SavesBinding);

        // WHY: The task ends before the host is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var activation = Task.Run(
            () => host.ChangeAsync(admin, "entra", 0, true, cancellationToken),
            cancellationToken);

        await ScimEntraRuleHost.ReachedAsync(decided.Reached, activation, cancellationToken);

        // Act
        pending.Release();
        var write = await held;
        decided.Release();
        var change = await activation;

        // Assert
        Assert.Equal((true, 1), (change.Accepted, change.Revision));
        Assert.Empty(change.Conflicts);
        Assert.Equal(
            ScimEntraRuleHost.Error(HttpStatusCode.ServiceUnavailable, null, ScimEntraRaceInventory.BusyDetail),
            ScimEntraRuleHost.ErrorOf(write));

        Assert.Equal((true, 1), await host.StateAsync(ScimEntraRaceInventory.Source, "entra", cancellationToken));

        Assert.Equal(
            ScimEntraRuleHost.Conflict(ScimEntraRaceInventory.Detail(operation)),
            ScimEntraRuleHost.ErrorOf(await inventory.WriteAsync(host, operation, cancellationToken)));

        var again = await ScimEntraRaceInventory.ActivateAgainAsync(host, 1, cancellationToken);
        Assert.True(again.Accepted);
        Assert.Empty(again.Conflicts);
    }
}
