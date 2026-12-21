namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed partial class ScimDeviceCredentialTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task SearchAsync_DisclosurePolicyChangesWhileTheSearchRuns_Returns503WithoutAScimType(
        int count
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PolicyChangeJourney.ArrangeAsync(count, false, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => journey.Search.SearchAsync(journey.Request, cancellationToken));

        // Assert
        var changed = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(503, changed.Status);
        Assert.Null(changed.ScimType);
    }

    [Fact]
    public async Task SearchAsync_ContinuationWhileTheDisclosurePolicyChanges_Returns400InvalidCursor()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PolicyChangeJourney.ArrangeAsync(1, true, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => journey.Search.SearchAsync(journey.Request, cancellationToken));

        // Assert
        var changed = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, changed.Status);
        Assert.Equal("invalidCursor", changed.ScimType);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(1, true)]
    public async Task SearchAsync_FreshSearchAfterTheDisclosurePolicyChanged_ReturnsTheCountAndTheRequestedPage(
        int count,
        bool continuation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PolicyChangeJourney.ArrangeAsync(count, continuation, cancellationToken);
        await ScimSqliteInventory.ArrangeRefusalAsync(() => journey.Search.SearchAsync(
            journey.Request,
            cancellationToken));

        // Act
        var fresh = await journey.Search.SearchAsync(journey.Request with { After = null }, cancellationToken);

        // Assert
        Assert.Equal(1, fresh.TotalResults);
        Assert.Equal(count, fresh.Resources.Count);
    }

    private sealed class PolicyChangeJourney : IAsyncDisposable
    {
        private readonly ScimSqliteInventory _inventory;
        private string _revision = "before";

        private PolicyChangeJourney(
            ScimSqliteInventory inventory,
            int count,
            bool continuation
        )
        {
            _inventory = inventory;
            Search = new EfScimIdentitySearch<DbContext>(
                inventory.Db,
                new ScimUserNamePreparation(),
                new ScimDeviceCredentialStore(disclosure: new QueryGrant(() => _revision)));

            Request = new ScimIdentitySearchRequest(
                s_scope,
                s_type,
                KeyFilter("pr"),
                null,
                false,
                1,
                count,
                true,
                continuation
                    ? new ScimSearchPosition("31", "31")
                    : null,
                (_, path) =>
                {
                    if (path == "key")
                    {
                        _revision = "after";
                    }

                    return true;
                },
                null,
                CanReadSchema: _ => true);
        }

        internal EfScimIdentitySearch<DbContext> Search { get; }
        internal ScimIdentitySearchRequest Request { get; }

        public ValueTask DisposeAsync() => _inventory.DisposeAsync();

        internal static async Task<PolicyChangeJourney> ArrangeAsync(
            int count,
            bool continuation,
            CancellationToken cancellationToken
        )
        {
            var inventory = await ScimSqliteInventory.OpenAsync(cancellationToken);
            await Store(inventory.Db, Protection())
                .CreateAsync(
                    s_scope,
                    s_type,
                    BluetoothDevice("02:00:00:00:00:01", PassKey, new { key = 0 }),
                    cancellationToken);

            return new PolicyChangeJourney(inventory, count, continuation);
        }
    }
}
