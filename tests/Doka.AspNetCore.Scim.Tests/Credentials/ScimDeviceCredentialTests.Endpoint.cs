using Doka.AspNetCore.Scim.Credentials;

namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed partial class ScimDeviceCredentialTests
{
    [Fact]
    public async Task CreateAsync_EndpointAppWhoseTokenTheDisclosurePolicyWithholds_Returns403AndStoresNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var inventory = await ScimSqliteInventory.OpenAsync(cancellationToken);
        var store = Store(
            inventory.Db,
            new ScimDeviceCredentialStore(Protection(), disclosure: new CredentialDenial()));

        var type = ScimDeviceResourceTypes.EndpointApp;
        var input = ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { type.BaseSchema.Id },
                    applicationType = "deviceControl",
                    applicationName = "controls",
                }),
            type);

        // Act
        var error = await Record.ExceptionAsync(() => store.CreateAsync(s_scope, type, input, cancellationToken));
        var resources = await inventory
            .Db
            .Set<ScimResourceRecord>()
            .ToListAsync(cancellationToken);

        var credentials = await inventory
            .Db
            .Set<ScimDeviceCredentialRecord>()
            .ToListAsync(cancellationToken);

        var journal = await inventory
            .Db
            .Set<ScimJournalEntry>()
            .ToListAsync(cancellationToken);

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(403, failure.Status);
        Assert.Empty(resources);
        Assert.Empty(credentials);
        Assert.Empty(journal);
    }

    [Fact]
    public async Task CreateAsync_EndpointAppWithoutADisclosurePolicy_ReturnsTheIssuedClientToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await TokenJourney.ArrangeAsync(TokenStep.Create, cancellationToken, false);

        // Act
        var created = await journey.CreateAsync(cancellationToken);

        // Assert
        Assert.Equal(
            32,
            Convert.FromBase64String(
                    created
                        .Resource
                        .GetProperty("clientToken")
                        .GetString()
                    ?? string.Empty)
                .Length);
    }

    [Fact]
    public async Task CreateAsync_EndpointAppWithADisclosurePolicy_IssuesA32ByteClientToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await TokenJourney.ArrangeAsync(TokenStep.Create, cancellationToken);

        // Act
        var created = await journey.CreateAsync(cancellationToken);

        // Assert
        Assert.Equal(
            32,
            Convert.FromBase64String(
                    Assert.IsType<string>(
                        created
                            .Resource
                            .GetProperty("clientToken")
                            .GetString(),
                        exactMatch: false))
                .Length);
    }

    [Fact]
    public async Task CreateAsync_TwoEndpointApps_IssuesDifferentClientTokens()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var first = await TokenJourney.ArrangeAsync(TokenStep.Create, cancellationToken);
        await using var second = await TokenJourney.ArrangeAsync(TokenStep.Create, cancellationToken);

        // Act
        await first.CreateAsync(cancellationToken);
        await second.CreateAsync(cancellationToken);

        // Assert
        Assert.NotEqual(first.Token, second.Token);
    }

    [Fact]
    public async Task GetAsync_StoreWithoutADisclosurePolicy_ReturnsTheIssuedClientToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await TokenJourney.ArrangeAsync(TokenStep.ReadWithoutDisclosure, cancellationToken);

        // Act
        var read = await journey.ReadWithoutDisclosureAsync(cancellationToken);

        // Assert
        Assert.NotNull(read);
        Assert.Equal(
            journey.Token,
            read
                .Resource
                .GetProperty("clientToken")
                .GetString());
    }

    [Fact]
    public async Task GetAsync_CallerWithoutTheFieldGrant_OmitsTheClientToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await TokenJourney.ArrangeAsync(TokenStep.ReadWithoutDisclosure, cancellationToken);

        // Act
        var read = await journey.ReadWithoutDisclosureAsync(
            cancellationToken,
            s_scope.WithReadPolicy((_, field) => field != "clientToken"));

        // Assert
        Assert.NotNull(read);
        Assert.False(read.Resource.TryGetProperty("clientToken", out _));
    }

    [Fact]
    public async Task SearchAsync_StoreWithoutADisclosurePolicy_ReturnsTheIssuedClientToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await TokenJourney.ArrangeAsync(TokenStep.ReadWithoutDisclosure, cancellationToken);

        // Act
        var page = await journey.SearchWithoutDisclosureAsync(_ => true, cancellationToken);

        // Assert
        Assert.Equal(
            journey.Token,
            Assert
                .Single(page.Snapshots ?? [])
                .Resource
                .GetProperty("clientToken")
                .GetString());
    }

    [Fact]
    public async Task SearchAsync_CallerWithoutTheFieldGrant_OmitsTheClientToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await TokenJourney.ArrangeAsync(TokenStep.ReadWithoutDisclosure, cancellationToken);

        // Act
        var page = await journey.SearchWithoutDisclosureAsync(field => field != "clientToken", cancellationToken);

        // Assert
        Assert.False(
            Assert
                .Single(page.Snapshots ?? [])
                .Resource
                .TryGetProperty("clientToken", out _));
    }

    [Fact]
    public async Task GetAsync_StoreWithADisclosurePolicy_ReturnsTheIssuedClientToken()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await TokenJourney.ArrangeAsync(TokenStep.ReadWithDisclosure, cancellationToken);

        // Act
        var authorized = await journey.ReadWithDisclosureAsync(cancellationToken);

        // Assert
        Assert.Equal(
            journey.Token,
            Assert
                .IsType<ScimResourceSnapshot>(authorized, exactMatch: false)
                .Resource
                .GetProperty("clientToken")
                .GetString());
    }

    [Fact]
    public async Task PatchAsync_UnrelatedFieldOfAnEndpointApp_KeepsTheSealedTokenOutOfTheJournal()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await TokenJourney.ArrangeAsync(TokenStep.Patch, cancellationToken);

        // Act
        var changed = await journey.PatchAsync(cancellationToken);
        var sealedRow = (await SealedRowsAsync(journey.Db, cancellationToken)).Single();
        var released = await journey
            .Db
            .Set<ScimJournalEntry>()
            .Select(item => EF.Property<string?>(item, "ReleasedValues"))
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(
            journey.Token,
            changed
                .Resource
                .GetProperty("clientToken")
                .GetString());

        Assert.True(sealedRow.Returnable);
        Assert.DoesNotContain(released, item => item?.Contains(journey.Token, StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task DeleteAsync_EndpointAppWithASealedToken_RemovesTheSealedRow()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await TokenJourney.ArrangeAsync(TokenStep.Delete, cancellationToken);

        // Act
        await journey.DeleteAsync(cancellationToken);
        var rows = await SealedRowsAsync(journey.Db, cancellationToken);

        // Assert
        Assert.Empty(rows);
    }

    private enum TokenStep
    {
        Create,
        ReadWithoutDisclosure,
        ReadWithDisclosure,
        Patch,
        Delete,
    }

    private sealed class TokenJourney : IAsyncDisposable
    {
        private readonly ScimSqliteInventory _inventory;
        private readonly ScimDeviceCredentialProtection _protection = Protection();
        private readonly ScimResourceTypeDefinition _type = ScimDeviceResourceTypes.EndpointApp;
        private readonly EfScimStore<DbContext> _writer;
        private string _id = string.Empty;

        private TokenJourney(
            ScimSqliteInventory inventory,
            bool disclosing
        )
        {
            _inventory = inventory;
            _writer = disclosing
                ? DisclosingStore(inventory.Db, _protection)
                : Store(inventory.Db, _protection);
        }

        internal DbContext Db => _inventory.Db;
        internal string Token { get; private set; } = string.Empty;

        public ValueTask DisposeAsync() => _inventory.DisposeAsync();

        internal static async Task<TokenJourney> ArrangeAsync(
            TokenStep before,
            CancellationToken cancellationToken,
            bool disclosing = true
        )
        {
            var journey = new TokenJourney(await ScimSqliteInventory.OpenAsync(cancellationToken), disclosing);
            await journey.ReplayAsync(before, cancellationToken);

            return journey;
        }

        internal async Task<ScimResourceSnapshot> CreateAsync(
            CancellationToken cancellationToken
        )
        {
            var input = ScimResourceInputValidator.Parse(
                JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        schemas = new[] { _type.BaseSchema.Id },
                        applicationType = "deviceControl",
                        applicationName = "controls",
                        clientToken = "ignored",
                    }),
                _type);

            var created = await _writer.CreateAsync(s_scope, _type, input, cancellationToken);
            _id = ScimSqliteInventory.IdOf(created);
            Token = Assert.IsType<string>(
                created
                    .Resource
                    .GetProperty("clientToken")
                    .GetString(),
                exactMatch: false);

            return created;
        }

        internal Task<ScimResourceSnapshot?> ReadWithoutDisclosureAsync(
            CancellationToken cancellationToken,
            ScimProvisioningScope? scope = null
        ) => Store(_inventory.Db, _protection)
            .GetAsync(scope ?? s_scope, _type, _id, cancellationToken);

        internal Task<ScimIdentityPage> SearchWithoutDisclosureAsync(
            Func<string, bool> readsField,
            CancellationToken cancellationToken
        ) => new EfScimIdentitySearch<DbContext>(
            _inventory.Db,
            new ScimUserNamePreparation(),
            new ScimDeviceCredentialStore(_protection)).SearchAsync(
            new ScimIdentitySearchRequest(
                s_scope,
                _type,
                null,
                null,
                false,
                1,
                100,
                true,
                null,
                (_, field) => readsField(field),
                [_id],
                CanReadSchema: _ => true),
            cancellationToken);

        internal Task<ScimResourceSnapshot?> ReadWithDisclosureAsync(
            CancellationToken cancellationToken
        ) => _writer.GetAsync(s_scope, _type, _id, cancellationToken);

        internal Task<ScimResourceSnapshot> PatchAsync(
            CancellationToken cancellationToken
        ) => _writer.PatchAsync(
            s_scope,
            _type,
            _id,
            Operations("""{"op":"replace","path":"applicationName","value":"renamed"}""", _type),
            null,
            cancellationToken);

        internal Task DeleteAsync(
            CancellationToken cancellationToken
        ) => _writer.DeleteAsync(s_scope, _type, _id, null, cancellationToken);

        private async Task ReplayAsync(
            TokenStep before,
            CancellationToken cancellationToken
        )
        {
            if (before == TokenStep.Create)
            {
                return;
            }

            await CreateAsync(cancellationToken);
            if (before == TokenStep.ReadWithoutDisclosure)
            {
                return;
            }

            await ReadWithoutDisclosureAsync(cancellationToken);
            if (before == TokenStep.ReadWithDisclosure)
            {
                return;
            }

            await ReadWithDisclosureAsync(cancellationToken);
            if (before == TokenStep.Patch)
            {
                return;
            }

            await PatchAsync(cancellationToken);
        }
    }
}
