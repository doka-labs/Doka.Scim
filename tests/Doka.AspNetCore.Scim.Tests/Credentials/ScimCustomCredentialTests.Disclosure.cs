using Doka.AspNetCore.Scim.Credentials;
using Microsoft.AspNetCore.DataProtection;

namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed partial class ScimCustomCredentialTests
{
    [Fact]
    public async Task CreateAsync_ProtectedFieldUnderANarrowReadGrant_DisclosesOnlyTheGrantedPathAndSealsTheRest()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DisclosureJourney.ArrangeAsync(DisclosureStep.Create, cancellationToken);

        // Act
        var created = await journey.CreateAsync(cancellationToken);
        var attributes = await journey
            .Db
            .Set<ScimAttributeRecord>()
            .ToListAsync(cancellationToken);

        var row = await journey
            .Db
            .Set<ScimDeviceCredentialRecord>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        AssertOnlyIssuedDisclosed(created.Resource, journey.Disclosure);
        Assert.DoesNotContain(attributes, x => x.AttributePath.Contains("material", StringComparison.Ordinal));
        Assert.DoesNotContain("fake-", Encoding.UTF8.GetString(row.Ciphertext), StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetAsync_ReaderWithoutTheReservedGrant_DisclosesOnlyTheGrantedPath()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DisclosureJourney.ArrangeAsync(
            DisclosureStep.ReadWithoutReservedGrant,
            cancellationToken);

        // Act
        var read = await journey.ReadWithoutReservedGrantAsync(cancellationToken);

        // Assert
        AssertOnlyIssuedDisclosed(
            Assert.IsType<ScimResourceSnapshot>(read, exactMatch: false)
                .Resource,
            journey.Disclosure);
    }

    [Fact]
    public async Task GetAsync_ActorWithoutDisclosure_HidesTheFieldAndRecordsNoRelease()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DisclosureJourney.ArrangeAsync(
            DisclosureStep.ReadAsAnotherActor,
            cancellationToken);

        // Act
        var hidden = await journey.ReadAsAnotherActorAsync(cancellationToken);

        // Assert
        Assert.False(
            Assert
                .IsType<ScimResourceSnapshot>(hidden, exactMatch: false)
                .Resource
                .TryGetProperty("material", out _));

        Assert.Empty(journey.Disclosure.Released);
    }

    [Fact]
    public async Task SearchAsync_CallerWithoutTheReservedGrant_DisclosesOnlyTheGrantedPath()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DisclosureJourney.ArrangeAsync(DisclosureStep.Search, cancellationToken);

        // Act
        var page = await journey.SearchAsync(cancellationToken);

        // Assert
        AssertOnlyIssuedDisclosed(
            Assert.Single(Assert.IsType<IReadOnlyList<ScimResourceSnapshot>>(page.Snapshots, exactMatch: false))
                .Resource,
            journey.Disclosure);
    }

    [Fact]
    public async Task DeleteAsync_ResourceWithAReturnableProtectedField_RemovesTheSealedRow()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await DisclosureJourney.ArrangeAsync(DisclosureStep.Delete, cancellationToken);

        // Act
        await journey.DeleteAsync(cancellationToken);
        var rows = await journey
            .Db
            .Set<ScimDeviceCredentialRecord>()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Empty(rows);
    }

    private static void AssertOnlyIssuedDisclosed(
        JsonElement body,
        Disclosure disclosure
    )
    {
        var fields = body
            .GetProperty("material")[0];

        Assert.Equal(
            "fake-issued",
            fields
                .GetProperty("issued")
                .GetString());

        Assert.False(fields.TryGetProperty("reserved", out _));
        Assert.Contains("material.issued", disclosure.Released);
        Assert.DoesNotContain("material.reserved", disclosure.Released);
    }

    private enum DisclosureStep
    {
        Create,
        ReadWithoutReservedGrant,
        ReadAsAnotherActor,
        Search,
        Delete,
    }

    private sealed class DisclosureJourney : IAsyncDisposable
    {
        private readonly ScimDeviceCredentialStore _credentials;
        private readonly ScimSqliteInventory _inventory;

        private readonly ScimProvisioningScope _narrow =
            s_scope.WithReadPolicy((_, field) => field != "material.reserved");

        private readonly ScimResourceTypeDefinition _type = new(
            "Laptop",
            "/Laptops",
            new ScimSchemaDefinition(
                "urn:example:laptop",
                "Laptop",
                [
                    new ScimAttributeDefinition(
                        "material",
                        ScimAttributeType.Complex,
                        multiValued: true,
                        requiresProtectedStorage: true,
                        subAttributes:
                        [
                            new ScimAttributeDefinition("issued", ScimAttributeType.Text),
                            new ScimAttributeDefinition("reserved", ScimAttributeType.Text),
                        ]),
                ]));

        private readonly EfScimStore<DbContext> _writer;
        private string _id = string.Empty;

        private DisclosureJourney(
            ScimSqliteInventory inventory
        )
        {
            _inventory = inventory;
            _credentials = new ScimDeviceCredentialStore(
                new ScimDeviceCredentialProtection(new EphemeralDataProtectionProvider()),
                customDisclosure: Disclosure);

            _writer = new EfScimStore<DbContext>(
                inventory.Db,
                new ScimUserNamePreparation(),
                TimeProvider.System,
                [],
                devices: _credentials,
                dataProtection: new EphemeralDataProtectionProvider());
        }

        internal Disclosure Disclosure { get; } = new();
        internal DbContext Db => _inventory.Db;

        public ValueTask DisposeAsync() => _inventory.DisposeAsync();

        internal static async Task<DisclosureJourney> ArrangeAsync(
            DisclosureStep before,
            CancellationToken cancellationToken
        )
        {
            var journey = new DisclosureJourney(await ScimSqliteInventory.OpenAsync(cancellationToken));
            await journey.ReplayAsync(before, cancellationToken);

            // WHY: Each test observes only the releases of its own act.
            journey.Disclosure.Released.Clear();

            return journey;
        }

        internal async Task<ScimResourceSnapshot> CreateAsync(
            CancellationToken cancellationToken
        )
        {
            var input = ScimResourceInputValidator.Parse(
                """
                    {"schemas":["urn:example:laptop"],"material":[{"issued":"fake-issued","reserved":"fake-reserved"}]}
                    """u8.ToArray(),
                _type);

            var created = await _writer.CreateAsync(_narrow, _type, input, cancellationToken);
            _id = ScimSqliteInventory.IdOf(created);

            return created;
        }

        internal Task<ScimResourceSnapshot?> ReadWithoutReservedGrantAsync(
            CancellationToken cancellationToken
        ) => _writer.GetAsync(_narrow, _type, _id, cancellationToken);

        internal Task<ScimResourceSnapshot?> ReadAsAnotherActorAsync(
            CancellationToken cancellationToken
        ) => _writer.GetAsync(
            new ScimProvisioningScope(s_scope.TenantId, s_scope.SourceId, "another"),
            _type,
            _id,
            cancellationToken);

        internal Task<ScimIdentityPage> SearchAsync(
            CancellationToken cancellationToken
        )
        {
            var search = new EfScimIdentitySearch<DbContext>(
                _inventory.Db,
                new ScimUserNamePreparation(),
                _credentials);

            var request = new ScimIdentitySearchRequest(
                s_scope,
                _type,
                null,
                null,
                false,
                1,
                100,
                true,
                null,
                (_, field) => field != "material.reserved",
                [_id],
                CanReadSchema: _ => true);

            return search.SearchAsync(request, cancellationToken);
        }

        internal Task DeleteAsync(
            CancellationToken cancellationToken
        ) => _writer.DeleteAsync(_narrow, _type, _id, null, cancellationToken);

        private async Task ReplayAsync(
            DisclosureStep before,
            CancellationToken cancellationToken
        )
        {
            if (before == DisclosureStep.Create)
            {
                return;
            }

            await CreateAsync(cancellationToken);
            if (before == DisclosureStep.ReadWithoutReservedGrant)
            {
                return;
            }

            await ReadWithoutReservedGrantAsync(cancellationToken);
            if (before == DisclosureStep.ReadAsAnotherActor)
            {
                return;
            }

            await ReadAsAnotherActorAsync(cancellationToken);
            if (before == DisclosureStep.Search)
            {
                return;
            }

            await SearchAsync(cancellationToken);
        }
    }
}
