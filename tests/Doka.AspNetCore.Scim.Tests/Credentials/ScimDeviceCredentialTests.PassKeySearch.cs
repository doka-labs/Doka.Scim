using Doka.AspNetCore.Scim.Credentials;

namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed partial class ScimDeviceCredentialTests
{
    private const string JustWorks = "urn:ietf:params:scim:schemas:extension:pairingJustWorks:2.0:Device";

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(10)]
    public void Bind_PassKeyComparisonsOverSubmittedAttributes_CompareTheSubmittedNumber(
        int number
    )
    {
        // Arrange
        var input = BluetoothDevice("02:00:00:00:00:01", PassKey, new { key = number });
        var evaluated = new ScimFilterEvaluator();

        // Act
        var below = evaluated
            .Bind(KeyFilter("lt 10"), s_type)(input.WritableAttributes);

        var above = evaluated
            .Bind(KeyFilter("gt 2"), s_type)(input.WritableAttributes);

        var zero = evaluated
            .Bind(KeyFilter("eq 0"), s_type)(input.WritableAttributes);

        // Assert
        Assert.Equal(number < 10, below);
        Assert.Equal(number > 2, above);
        Assert.Equal(number == 0, zero);
    }

    [Fact]
    public async Task SearchAsync_PassKeyPresenceFilterWithPageSizeOne_CountsSealedKeysOfTheSourceWithoutAPlainIndex()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PresenceJourney.ArrangeAsync(cancellationToken);

        // Act
        var first = await journey.Search.SearchAsync(journey.Request, cancellationToken);
        var attributes = await journey
            .Db
            .Set<ScimAttributeRecord>()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(3, first.TotalResults);
        var firstId = Assert.Single(first.Resources)
            .Id;

        Assert.Contains(firstId, journey.Ids);
        Assert.DoesNotContain(attributes, x => x is { SchemaId: PassKey, AttributePath: "key" });
    }

    [Fact]
    public async Task SearchAsync_PassKeyPresenceFilterContinuedAfterTheFirstPage_ReturnsAnotherDevice()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PresenceJourney.ArrangeAsync(cancellationToken);
        var first = await journey.Search.SearchAsync(journey.Request, cancellationToken);
        var firstId = first.Resources.Single()
            .Id;

        // Act
        var next = await journey.Search.SearchAsync(journey.Request with { After = first.Next }, cancellationToken);

        // Assert
        Assert.NotEqual(
            firstId,
            Assert.Single(next.Resources)
                .Id);
    }

    [Theory]
    [InlineData("gt -1", 3)]
    [InlineData("ge 0", 3)]
    [InlineData("le 999999", 3)]
    [InlineData("gt 999999", 0)]
    [InlineData("lt 0", 0)]
    [InlineData("lt 1000000", 3)]
    [InlineData("eq 1000000", 0)]
    [InlineData("eq null", 1)]
    [InlineData("le -123456789012345678901", 0)]
    public async Task SearchAsync_PassKeyComparisonDecidedByTheValueRange_ReturnsTheCountWithoutReadingTheKeys(
        string predicate,
        int expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PresenceJourney.ArrangeAsync(cancellationToken);

        // Act
        var page = await journey.Search.SearchAsync(
            journey.Request with { Filter = KeyFilter(predicate) },
            cancellationToken);

        // Assert
        Assert.Equal(expected, page.TotalResults);
    }

    [Theory]
    [InlineData("disclosureWithoutQueryGrant", 403, null)]
    [InlineData("keyFieldNotReadable", 403, null)]
    [InlineData("bluetoothSchemaNotReadable", 403, null)]
    [InlineData("equalityOnTheSealedValue", 400, "invalidFilter")]
    [InlineData("orderingOnTheSealedValue", 400, "invalidFilter")]
    [InlineData("equalityOnTheSealedConfirmation", 400, "invalidFilter")]
    [InlineData("sortOnTheSealedValue", 400, "invalidFilter")]
    [InlineData("markerSortWithoutSchemaGrant", 403, null)]
    [InlineData("markerSortWithoutFieldGrant", 403, null)]
    public async Task SearchAsync_PassKeyQueryNotPermittedOrNotAnswerableFromSealedRows_ThrowsTheProtocolError(
        string variant,
        int status,
        string? keyword
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PresenceJourney.ArrangeAsync(cancellationToken);
        var markerSort = journey.Request with
        {
            Filter = null,
            SortBy = JustWorks + ":key",
        };

        var search = variant == "disclosureWithoutQueryGrant"
            ? journey.SearchWithoutQueryGrant()
            : journey.Search;

        var request = variant switch
        {
            "disclosureWithoutQueryGrant" => journey.Request,
            "keyFieldNotReadable" => journey.Request with { CanReadField = (_, name) => name != "key" },
            "bluetoothSchemaNotReadable" => journey.Request with { CanReadSchema = schema => schema != Ble },
            "equalityOnTheSealedValue" => journey.Request with { Filter = KeyFilter("eq 2") },
            "orderingOnTheSealedValue" => journey.Request with { Filter = KeyFilter("gt 2") },
            "equalityOnTheSealedConfirmation" => journey.Request with
            {
                Filter = PairingFilter(OutOfBand + ":confirmationNumber eq 2"),
            },
            "sortOnTheSealedValue" => journey.Request with
            {
                Filter = null,
                SortBy = PassKey + ":key",
            },
            "markerSortWithoutSchemaGrant" => markerSort with { CanReadSchema = schema => schema != Ble },
            "markerSortWithoutFieldGrant" => markerSort with { CanReadField = (_, name) => name != "key" },
            _ => throw new ArgumentOutOfRangeException(nameof(variant)),
        };

        // Act
        var error = await Record.ExceptionAsync(() => search.SearchAsync(request, cancellationToken));

        // Assert
        var refusal = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(status, refusal.Status);
        Assert.Equal(keyword, refusal.ScimType);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SearchAsync_SortByTheUnsealedMarkerKey_ReturnsTheFirstPageInIdOrderWithoutASortValue(
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PresenceJourney.ArrangeAsync(cancellationToken);

        // Act
        var page = await journey.Search.SearchAsync(journey.MarkerSort(descending), cancellationToken);

        // Assert
        Assert.Equal(journey.ExpectedIds[..2], page.Resources.Select(item => item.Id));
        Assert.NotNull(page.Next);
        Assert.Null(page.Next.SortValue);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SearchAsync_SortByTheUnsealedMarkerKeyContinued_ReturnsTheLastPageWithAWayBack(
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PresenceJourney.ArrangeAsync(cancellationToken);
        var sort = journey.MarkerSort(descending);
        var page = await journey.Search.SearchAsync(sort, cancellationToken);

        // Act
        var second = await journey.Search.SearchAsync(sort with { After = page.Next }, cancellationToken);

        // Assert
        Assert.Equal(journey.ExpectedIds[2..], second.Resources.Select(item => item.Id));
        Assert.Null(second.Next);
        Assert.NotNull(second.Previous);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SearchAsync_SortByTheUnsealedMarkerKeyBackward_ReturnsTheFirstPageAgain(
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PresenceJourney.ArrangeAsync(cancellationToken);
        var sort = journey.MarkerSort(descending);
        var page = await journey.Search.SearchAsync(sort, cancellationToken);
        var second = await journey.Search.SearchAsync(sort with { After = page.Next }, cancellationToken);

        // Act
        var back = await journey.Search.SearchAsync(
            sort with
            {
                After = second.Previous,
                Backward = true,
            },
            cancellationToken);

        // Assert
        Assert.Equal(journey.ExpectedIds[..2], back.Resources.Select(item => item.Id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SearchAsync_SortByTheUnsealedMarkerKeyFromStartIndexThree_ReturnsTheLastPage(
        bool descending
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await PresenceJourney.ArrangeAsync(cancellationToken);
        var sort = journey.MarkerSort(descending);

        // Act
        var offset = await journey.Search.SearchAsync(sort with { StartIndex = 3 }, cancellationToken);

        // Assert
        Assert.Equal(journey.ExpectedIds[2..], offset.Resources.Select(item => item.Id));
    }

    private static ScimFilter KeyFilter(
        string expression
    ) => PairingFilter(PassKey + ":key " + expression);

    private static ScimFilter PairingFilter(
        string expression
    ) => ScimFilterParser.TryParse(expression, out var filter, out _)
        ? filter
        : throw new InvalidOperationException("The arranged filter is expected to parse.");

    private sealed class PresenceJourney : IAsyncDisposable
    {
        private readonly ScimSqliteInventory _inventory;
        private readonly ScimDeviceCredentialProtection _protection = Protection();
        private readonly EfScimStore<DbContext> _writer;

        private PresenceJourney(
            ScimSqliteInventory inventory
        )
        {
            _inventory = inventory;
            var credentials = new ScimDeviceCredentialStore(_protection, disclosure: new QueryGrant());
            _writer = Store(inventory.Db, credentials);
            Search = new EfScimIdentitySearch<DbContext>(inventory.Db, new ScimUserNamePreparation(), credentials);
            Request = new ScimIdentitySearchRequest(
                s_scope,
                s_type,
                KeyFilter("pr"),
                null,
                false,
                1,
                1,
                true,
                null,
                (_, _) => true,
                null,
                CanReadSchema: _ => true);
        }

        internal DbContext Db => _inventory.Db;
        internal List<string> Ids { get; } = [];
        internal string[] ExpectedIds { get; private set; } = [];
        internal EfScimIdentitySearch<DbContext> Search { get; }
        internal ScimIdentitySearchRequest Request { get; }

        public ValueTask DisposeAsync() => _inventory.DisposeAsync();

        internal static async Task<PresenceJourney> ArrangeAsync(
            CancellationToken cancellationToken
        )
        {
            var journey = new PresenceJourney(await ScimSqliteInventory.OpenAsync(cancellationToken));
            foreach (var number in new[] { 0, 2, 10 })
            {
                // WHY: MAC addresses are unique within the tenant, so every device carries its own.
                var address = "02:00:00:00:01:" + Convert.ToHexString([(byte)number]);
                var input = BluetoothDevice(address, PassKey, new { key = number });
                var saved = await journey._writer.CreateAsync(s_scope, s_type, input, cancellationToken);
                journey.Ids.Add(ScimSqliteInventory.IdOf(saved));
                if (number == 0)
                {
                    await journey._writer.CreateAsync(
                        new ScimProvisioningScope(s_scope.TenantId, "another", s_scope.ActorId),
                        s_type,
                        BluetoothDevice("02:00:00:00:02:00", PassKey, new { key = number }),
                        cancellationToken);
                }
            }

            var marker = await journey._writer.CreateAsync(
                s_scope,
                s_type,
                BluetoothDevice("02:00:00:00:00:02", JustWorks, new { key = (int?)null }),
                cancellationToken);

            journey.ExpectedIds = journey
                .Ids
                .Append(ScimSqliteInventory.IdOf(marker))
                .Order(StringComparer.Ordinal)

                // WHY: The fluent chain stays an explicit materialization instead of a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();

            return journey;
        }

        internal EfScimIdentitySearch<DbContext> SearchWithoutQueryGrant() => new(
            _inventory.Db,
            new ScimUserNamePreparation(),
            new ScimDeviceCredentialStore(_protection, disclosure: new CredentialReader()));

        internal ScimIdentitySearchRequest MarkerSort(
            bool descending
        ) => Request with
        {
            Filter = null,
            SortBy = JustWorks + ":key",
            Count = 2,
            Descending = descending,
        };
    }
}
