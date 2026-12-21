using Doka.Scim.Protocol.Patch;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimPrivateGeneratedChildSpecification<TServer>
{
    private const string CardListPatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
         {"op":"add","path":"cards","value":[{"value":"north"}]},{"op":"replace","path":"cards",
         "value":[{"value":"west"},{"value":"north"},{"value":"east"}]}]}
        """;

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task UpdateCardList_GeneratedStampOfTheWrongType_Throws503(
        int databaseLevel,
        int efLevel,
        bool patch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await CreatePrivateStoreAsync(
            databaseLevel,
            efLevel,
            new ListGenerator(true),
            cancellationToken);

        var id = await CreateCardListAsync(store, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => UpdateCardListAsync(store, id, patch, cancellationToken));

        // Assert
        Assert.Equal(
            503,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);
    }

    [Theory]
    [DatabaseLines(true)]
    [DatabaseLines(false)]
    public async Task UpdateCardList_NewOwnerAdded_AdvancesTheRevisionOnceForARepeatedUpdate(
        int databaseLevel,
        int efLevel,
        bool patch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await CreatePrivateStoreAsync(
            databaseLevel,
            efLevel,
            new ListGenerator(false),
            cancellationToken);

        var created = await store.Service.CreateAsync(
            ScimPrivateGeneratedChildValues.Shared.Scope,
            ScimPrivateGeneratedChildValues.CardList,
            CardList(ScimPrivateGeneratedChildValues.InitialCards),
            cancellationToken);

        // Act
        var replaced = await UpdateCardListAsync(store, ResourceId(created), patch, cancellationToken);
        var repeated = await UpdateCardListAsync(store, ResourceId(created), patch, cancellationToken);

        // Assert
        Assert.Equal(created.Revision + 1, replaced.Revision);
        Assert.Equal(replaced.Revision, repeated.Revision);
    }

    [Theory]
    [DatabaseLines(true, true)]
    [DatabaseLines(true, false)]
    [DatabaseLines(false, true)]
    [DatabaseLines(false, false)]
    public async Task UpdateCardList_ExistingAndNewOwners_GeneratesOnlyForTheNewOwner(
        int databaseLevel,
        int efLevel,
        bool failOnUpdate,
        bool patch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var generator = new ListGenerator(failOnUpdate);
        await using var store = await CreatePrivateStoreAsync(databaseLevel, efLevel, generator, cancellationToken);
        var id = await CreateCardListAsync(store, cancellationToken);

        // Act
        await RunCardListUpdatesAsync(store, id, failOnUpdate, patch, cancellationToken);

        // Assert
        Assert.Equal(2, generator.Calls);
        Assert.Equal(
            [
                ["/cards/0/stamp", "/cards/1/stamp"],
                ["/cards/1/stamp"],
            ],
            generator.Targets);

        Assert.False(generator.SawPrivateValue);
    }

    [Theory]
    [DatabaseLines(true, true, 1)]
    [DatabaseLines(true, false, 1)]
    [DatabaseLines(false, true, 2)]
    [DatabaseLines(false, false, 2)]
    public async Task UpdateCardList_ExistingAndNewOwners_JournalsOnlyCommittedWrites(
        int databaseLevel,
        int efLevel,
        bool failOnUpdate,
        bool patch,
        int journal
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await CreatePrivateStoreAsync(
            databaseLevel,
            efLevel,
            new ListGenerator(failOnUpdate),
            cancellationToken);

        var id = await CreateCardListAsync(store, cancellationToken);

        // Act
        await RunCardListUpdatesAsync(store, id, failOnUpdate, patch, cancellationToken);

        // Assert
        Assert.Equal(
            journal,
            await store
                .Db
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    [Theory]
    [DatabaseLines(true, true, null)]
    [DatabaseLines(true, false, null)]
    [DatabaseLines(false, true, "new")]
    [DatabaseLines(false, false, "new")]
    public async Task UpdateCardList_ExistingAndNewOwners_KeepsTheExistingStampsAndSkippedOptionalValues(
        int databaseLevel,
        int efLevel,
        bool failOnUpdate,
        bool patch,
        string? northStamp
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var store = await CreatePrivateStoreAsync(
            databaseLevel,
            efLevel,
            new ListGenerator(failOnUpdate),
            cancellationToken);

        var id = await CreateCardListAsync(store, cancellationToken);

        // Act
        await RunCardListUpdatesAsync(store, id, failOnUpdate, patch, cancellationToken);

        // Assert
        using var plain = await ReadPrivateEnvelopeAsync(store, id, cancellationToken);
        var cards = plain
            .RootElement
            .GetProperty("/cards")
            .EnumerateArray()
            .ToDictionary(card => card
                    .GetProperty("value")
                    .GetString()
                ?? string.Empty);

        Assert.Equal(
            "original",
            cards["east"]
                .GetProperty("stamp")
                .GetString());

        Assert.False(
            cards["west"]
                .TryGetProperty("stamp", out _));

        Assert.Equal(
            northStamp,
            cards.TryGetValue("north", out var north)
                ? north
                    .GetProperty("stamp")
                    .GetString()
                : null);
    }

    private static ScimResourceInput CardList(
        string[] labels
    ) => ScimResourceInputValidator.Parse(
        JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                schemas = new[] { ScimPrivateGeneratedChildValues.Shared.Schema },
                cards = labels.Select(value => new { value }),
            }),
        ScimPrivateGeneratedChildValues.CardList);

    private static async Task<string> CreateCardListAsync(
        PrivateStore store,
        CancellationToken cancellationToken
    ) => ResourceId(
        await store.Service.CreateAsync(
            ScimPrivateGeneratedChildValues.Shared.Scope,
            ScimPrivateGeneratedChildValues.CardList,
            CardList(ScimPrivateGeneratedChildValues.InitialCards),
            cancellationToken));

    /// <summary>Moves the list to west, north, east: by replacement, or by a patch that first adds north.</summary>
    private static Task<ScimResourceSnapshot> UpdateCardListAsync(
        PrivateStore store,
        string id,
        bool patch,
        CancellationToken cancellationToken
    )
    {
        if (!patch)
        {
            return store.Service.ReplaceAsync(
                ScimPrivateGeneratedChildValues.Shared.Scope,
                ScimPrivateGeneratedChildValues.CardList,
                id,
                CardList(ScimPrivateGeneratedChildValues.UpdatedCards),
                null,
                cancellationToken);
        }

        using var request = JsonDocument.Parse(CardListPatch);

        return store.Service.PatchAsync(
            ScimPrivateGeneratedChildValues.Shared.Scope,
            ScimPrivateGeneratedChildValues.CardList,
            id,
            ScimPatchParser.ParseElement(request.RootElement, ScimPrivateGeneratedChildValues.CardList),
            null,
            cancellationToken);
    }

    /// <summary>
    /// Runs the list update once when the generator fails it, otherwise twice to show the repeat is a no-op.
    /// </summary>
    private static async Task RunCardListUpdatesAsync(
        PrivateStore store,
        string id,
        bool failOnUpdate,
        bool patch,
        CancellationToken cancellationToken
    )
    {
        if (failOnUpdate)
        {
            _ = await Record.ExceptionAsync(() => UpdateCardListAsync(store, id, patch, cancellationToken));

            return;
        }

        await UpdateCardListAsync(store, id, patch, cancellationToken);
        await UpdateCardListAsync(store, id, patch, cancellationToken);
    }

    /// <summary>
    /// Generator double for the private card list: stamps the first new owner on creation and the new owner on
    /// update, and records the targets it was asked for and whether the client list ever reached it.
    /// </summary>
    private sealed class ListGenerator : IScimReadOnlyAttributeGenerator<Host>
    {
        private readonly bool _failOnUpdate;

        public ListGenerator(
            bool failOnUpdate
        )
        {
            _failOnUpdate = failOnUpdate;
        }

        public int Calls { get; private set; }

        public bool SawPrivateValue { get; private set; }

        public List<string[]> Targets { get; } = [];

        public Task<IReadOnlyDictionary<string, JsonElement>> GenerateAsync(
            Host context,
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string resourceId,
            JsonElement submitted,
            CancellationToken cancellationToken
        )
        {
            Calls++;
            SawPrivateValue |= submitted.TryGetProperty("cards", out _);

            return Task.FromResult<IReadOnlyDictionary<string, JsonElement>>(new Dictionary<string, JsonElement>());
        }

        public Task<IReadOnlyDictionary<string, JsonElement>> GeneratePrivateChildrenAsync(
            Host context,
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition type,
            string resourceId,
            JsonElement submitted,
            IReadOnlyList<string> targets,
            CancellationToken cancellationToken
        )
        {
            SawPrivateValue |= submitted.TryGetProperty("cards", out _);

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            Targets.Add(targets.ToArray());
            var assignments = new Dictionary<string, JsonElement>
            {
                [targets[0]] = Calls == 1
                    ? JsonSerializer.SerializeToElement("original")
                    : _failOnUpdate
                        ? JsonSerializer.SerializeToElement(47)
                        : JsonSerializer.SerializeToElement("new"),
            };

            return Task.FromResult<IReadOnlyDictionary<string, JsonElement>>(assignments);
        }
    }
}
