namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed partial class ScimCustomCredentialTests
{
    [Fact]
    public async Task PatchAsync_AddsToPrivateLists_MergesNewValuesAndMovesThePrimaryWithoutJournalingValues()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await ListJourney.ArrangeAsync(ListStep.Add, cancellationToken);

        // Act
        var written = await journey.AddAsync(cancellationToken);
        var stored = await journey.StoredAsync(cancellationToken);
        var journal = await journey
            .Db
            .Set<ScimJournalEntry>()
            .AsNoTracking()
            .OrderBy(entry => entry.Revision)
            .ToListAsync(cancellationToken);

        var released = await journey
            .Db
            .Set<ScimJournalEntry>()
            .Where(entry => entry.Revision == written.Revision)
            .Select(entry => EF.Property<string?>(entry, "ReleasedValues"))
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(journey.Created.Revision + 1, written.Revision);
        Assert.Equal(
            ["Fixture-First", "fixture-second", "fixture-third"],
            stored["/tokens"]
                .EnumerateArray()
                .Select(e => e.GetString()));

        Assert.Equal(
            [1, 2],
            stored["/secrets"]
                .EnumerateArray()
                .Select(e => e
                    .GetProperty("count")
                    .GetInt32()));

        Assert.Equal(
            "fixture-after",
            stored["/privateNote"]
                .GetString());

        Assert.False(
            stored["/contacts"][0]
                .GetProperty("primary")
                .GetBoolean());

        Assert.True(
            stored["/contacts"][1]
                .GetProperty("primary")
                .GetBoolean());

        Assert.Contains("tokens", journal[1].ChangedAttributes, StringComparison.Ordinal);
        Assert.DoesNotContain("fixture-", released ?? string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task PatchAsync_AddOfAContactThatDuplicatesAnExistingOneAfterAnotherAdd_Returns400()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await ListJourney.ArrangeAsync(ListStep.AddDuplicateContact, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => journey.AddDuplicateContactAsync(cancellationToken));

        // Assert
        var invalid = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, invalid.Status);
    }

    [Fact]
    public async Task PatchAsync_AddOfASecondImmutablePrimary_ThrowsMutabilityError()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await ListJourney.ArrangeAsync(ListStep.AddImmutablePrimary, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => journey.AddImmutablePrimaryAsync(cancellationToken));

        // Assert
        var immutable = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("mutability", immutable.ScimType);
    }

    [Fact]
    public async Task PatchAsync_AddOfTwoPrimaryContactsInOneValue_Returns400()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await ListJourney.ArrangeAsync(ListStep.AddTwoPrimaries, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => journey.AddTwoPrimariesAsync(cancellationToken));

        // Assert
        var duplicatePrimaries = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(400, duplicatePrimaries.Status);
    }

    [Fact]
    public async Task PatchAsync_AddsOnlyRepeatingStoredPrivateValues_KeepsRevisionJournalAndEnvelope()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await ListJourney.ArrangeAsync(ListStep.RepeatAdds, cancellationToken);

        // Act
        var replay = await journey.RepeatAddsAsync(cancellationToken);
        var journal = await journey
            .Db
            .Set<ScimJournalEntry>()
            .AsNoTracking()
            .OrderBy(entry => entry.Revision)
            .ToListAsync(cancellationToken);

        var envelope = await journey.EnvelopeAsync(cancellationToken);

        // Assert
        Assert.Equal(journey.Written.Revision, replay.Revision);
        Assert.DoesNotContain("fixture-", replay.Resource.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(2, journal.Count);
        Assert.Equal(journey.WrittenEnvelope, envelope);
    }

    private enum ListStep
    {
        Add,
        AddDuplicateContact,
        AddImmutablePrimary,
        AddTwoPrimaries,
        RepeatAdds,
    }

    private sealed class ListJourney : IAsyncDisposable
    {
        private readonly ScimResourceTypeDefinition _type = new(
            "Warehouse",
            "/Warehouses",
            new ScimSchemaDefinition(
                "urn:example:warehouse",
                "Warehouse",
                [
                    new ScimAttributeDefinition(
                        "tokens",
                        ScimAttributeType.Text,
                        multiValued: true,
                        returned: ScimReturned.Never),
                    new ScimAttributeDefinition(
                        "contacts",
                        ScimAttributeType.Complex,
                        multiValued: true,
                        returned: ScimReturned.Never,
                        subAttributes:
                        [
                            new ScimAttributeDefinition("type", ScimAttributeType.Text),
                            new ScimAttributeDefinition("value", ScimAttributeType.Text),
                            new ScimAttributeDefinition("primary", ScimAttributeType.Boolean),
                        ]),
                    new ScimAttributeDefinition(
                        "lockedContacts",
                        ScimAttributeType.Complex,
                        multiValued: true,
                        returned: ScimReturned.Never,
                        subAttributes:
                        [
                            new ScimAttributeDefinition(
                                "primary",
                                ScimAttributeType.Boolean,
                                mutability: ScimMutability.Immutable),
                            new ScimAttributeDefinition("name", ScimAttributeType.Text),
                        ]),
                    .. s_type.BaseSchema.Attributes,
                ]));

        private readonly ScimPrivateVault _vault;
        private string _id = string.Empty;

        private ListJourney(
            ScimPrivateVault vault
        )
        {
            _vault = vault;
        }

        internal ScimResourceSnapshot Created
        {
            get => field ?? throw new InvalidOperationException("Created is read before the scenario sets it.");
            private set;
        }

        internal ScimResourceSnapshot Written
        {
            get => field ?? throw new InvalidOperationException("Written is read before the scenario sets it.");
            private set;
        }

        internal byte[] WrittenEnvelope { get; private set; } = [];
        internal DbContext Db => _vault.Db;

        public ValueTask DisposeAsync() => _vault.DisposeAsync();

        internal static async Task<ListJourney> ArrangeAsync(
            ListStep before,
            CancellationToken cancellationToken
        )
        {
            var journey = new ListJourney(await ScimPrivateVault.OpenAsync(cancellationToken));
            await journey.ReplayAsync(before, cancellationToken);

            return journey;
        }

        internal async Task<ScimResourceSnapshot> AddAsync(
            CancellationToken cancellationToken
        )
        {
            Written = await PatchAsync(
                """
                {"op":"add","path":"tokens","value":["fixture-first","fixture-second"]},
                {"op":"add","value":{"tokens":["FIXTURE-SECOND","fixture-third"],"secrets":[{"count":1},{"count":2}]}},
                {"op":"add","path":"contacts","value":[{"type":"work","value":"fixture-next","primary":true}]},
                {"op":"add","path":"privateNote","value":"fixture-after"}
                """,
                cancellationToken);

            WrittenEnvelope = await _vault.EnvelopeAsync(cancellationToken);

            return Written;
        }

        internal Task<ScimResourceSnapshot> AddDuplicateContactAsync(
            CancellationToken cancellationToken
        ) => PatchAsync(
            """
            {"op":"add","path":"tokens","value":["fixture-rollback"]},
            {"op":"add","path":"contacts","value":[{"type":"work","value":"FIXTURE-NEXT","primary":false}]}
            """,
            cancellationToken);

        internal Task<ScimResourceSnapshot> AddImmutablePrimaryAsync(
            CancellationToken cancellationToken
        ) => PatchAsync(
            """
            {"op":"add","path":"lockedContacts","value":[{"name":"new","PRIMARY":true}]}
            """,
            cancellationToken);

        internal Task<ScimResourceSnapshot> AddTwoPrimariesAsync(
            CancellationToken cancellationToken
        ) => PatchAsync(
            """
            {"op":"add","path":"contacts","value":[{"type":"work","value":"a","Primary":true},{"type":"work",
            "value":"b","PRIMARY":true}]}
            """,
            cancellationToken);

        internal Task<ScimResourceSnapshot> RepeatAddsAsync(
            CancellationToken cancellationToken
        ) => PatchAsync(
            """
            {"op":"add","path":"tokens","value":["FIXTURE-FIRST","FIXTURE-THIRD"]},
            {"op":"add","path":"secrets","value":[{"count":2}]}
            """,
            cancellationToken);

        internal Task<Dictionary<string, JsonElement>> StoredAsync(
            CancellationToken cancellationToken
        ) => _vault.StoredAsync(Binding(_id, _type), cancellationToken);

        internal Task<byte[]> EnvelopeAsync(
            CancellationToken cancellationToken
        ) => _vault.EnvelopeAsync(cancellationToken);

        private async Task ReplayAsync(
            ListStep before,
            CancellationToken cancellationToken
        )
        {
            var input = ScimResourceInputValidator.Parse(
                """
                    {"schemas":["urn:example:warehouse"],"tokens":["Fixture-First"],"secrets":[{"count":1}],
                    "privateNote":"fixture-before",
                     "contacts":[{"type":"work","value":"fixture-first","primary":true}],
                     "lockedContacts":[{"name":"old","primary":true}]}
                    """u8.ToArray(),
                _type);

            Created = await _vault.Writer.CreateAsync(s_scope, _type, input, cancellationToken);
            _id = ScimSqliteInventory.IdOf(Created);
            if (before == ListStep.Add)
            {
                return;
            }

            await AddAsync(cancellationToken);
            if (before == ListStep.AddDuplicateContact)
            {
                return;
            }

            await ScimSqliteInventory.ArrangeRefusalAsync(() => AddDuplicateContactAsync(cancellationToken));
            if (before == ListStep.AddImmutablePrimary)
            {
                return;
            }

            await ScimSqliteInventory.ArrangeRefusalAsync(() => AddImmutablePrimaryAsync(cancellationToken));
            if (before == ListStep.AddTwoPrimaries)
            {
                return;
            }

            await ScimSqliteInventory.ArrangeRefusalAsync(() => AddTwoPrimariesAsync(cancellationToken));
        }

        private Task<ScimResourceSnapshot> PatchAsync(
            string operations,
            CancellationToken cancellationToken
        ) => _vault.Writer.PatchAsync(s_scope, _type, _id, Operations(operations, _type), null, cancellationToken);
    }
}
