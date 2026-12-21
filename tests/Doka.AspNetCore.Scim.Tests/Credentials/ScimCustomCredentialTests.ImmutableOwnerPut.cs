namespace Doka.AspNetCore.Scim.Tests.Credentials;

public sealed partial class ScimCustomCredentialTests
{
    private const string BadgeWithToken = """{"label":"A","token":"fixture-one"}""";

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task CreateAsync_ImmutableOwnerWithAWriteOnlyChild_OmitsTheChildFromTheRepresentation(
        bool asExtension,
        bool multiValued
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await BadgeJourney.ArrangeAsync(
            asExtension,
            multiValued,
            BadgeStep.Create,
            cancellationToken);

        // Act
        var first = await journey.CreateFirstAsync(cancellationToken);

        // Assert
        Assert.DoesNotContain("fixture-one", first.Resource.GetRawText(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false, BadgeWithToken)]
    [InlineData(false, false, """{"label":"A"}""")]
    [InlineData(false, false, null)]
    [InlineData(false, true, BadgeWithToken)]
    [InlineData(false, true, """{"label":"A"}""")]
    [InlineData(false, true, null)]
    [InlineData(true, false, BadgeWithToken)]
    [InlineData(true, false, """{"label":"A"}""")]
    [InlineData(true, false, null)]
    [InlineData(true, true, BadgeWithToken)]
    [InlineData(true, true, """{"label":"A"}""")]
    [InlineData(true, true, null)]
    public async Task ReplaceAsync_ImmutableOwnerRepeatedOrOmitted_KeepsTheRevisionWithoutReturningTheChild(
        bool asExtension,
        bool multiValued,
        string? badge
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await BadgeJourney.ArrangeAsync(
            asExtension,
            multiValued,
            BadgeStep.Repeat,
            cancellationToken);

        // Act
        var replay = await journey.ReplaceFirstAsync(badge, cancellationToken);

        // Assert
        Assert.Equal(journey.First.Revision, replay.Revision);
        Assert.DoesNotContain("fixture-one", replay.Resource.GetRawText(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, false, """{"label":"A","token":"fixture-two"}""")]
    [InlineData(false, false, """{"label":"A","token":null}""")]
    [InlineData(false, true, """{"label":"A","token":"fixture-two"}""")]
    [InlineData(false, true, """{"label":"A","token":null}""")]
    [InlineData(true, false, """{"label":"A","token":"fixture-two"}""")]
    [InlineData(true, false, """{"label":"A","token":null}""")]
    [InlineData(true, true, """{"label":"A","token":"fixture-two"}""")]
    [InlineData(true, true, """{"label":"A","token":null}""")]
    public async Task ReplaceAsync_WriteOnlyChildOfAnImmutableOwnerChangedOrCleared_ThrowsMutabilityAndKeepsTheEnvelope(
        bool asExtension,
        bool multiValued,
        string badge
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await BadgeJourney.ArrangeAsync(
            asExtension,
            multiValued,
            BadgeStep.Change,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => journey.ReplaceFirstAsync(badge, cancellationToken));
        var unchanged = await journey.EnvelopeAsync(cancellationToken);
        var journal = await journey.JournalCountAsync(cancellationToken);

        // Assert
        var error = Assert.IsType<ScimProtocolException>(failure);
        Assert.Equal(400, error.Status);
        Assert.Equal("mutability", error.ScimType);
        Assert.DoesNotContain("fixture-", error.Message, StringComparison.Ordinal);
        Assert.Equal(journey.FirstEnvelope, unchanged);
        Assert.Equal(1, journal);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ReplaceAsync_WriteOnlyChildAddedToAnImmutableOwnerCreatedWithoutIt_ThrowsMutabilityError(
        bool asExtension,
        bool multiValued
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await BadgeJourney.ArrangeAsync(
            asExtension,
            multiValued,
            BadgeStep.AddTokenToOwnerWithoutOne,
            cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => journey.AddTokenToOwnerWithoutOneAsync(cancellationToken));

        // Assert
        var changed = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("mutability", changed.ScimType);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ReplaceAsync_OwnerHoldingOnlyAWriteOnlyChildOmitted_KeepsTheRevision(
        bool asExtension,
        bool multiValued
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await BadgeJourney.ArrangeAsync(
            asExtension,
            multiValued,
            BadgeStep.OmitPrivateOnlyOwner,
            cancellationToken);

        // Act
        var repeated = await journey.OmitPrivateOnlyOwnerAsync(cancellationToken);

        // Assert
        Assert.Equal(journey.PrivateOnly.Revision, repeated.Revision);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ReplaceAsync_OwnerHoldingOnlyAWriteOnlyChildGivenAnotherValue_ThrowsMutabilityError(
        bool asExtension,
        bool multiValued
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await BadgeJourney.ArrangeAsync(
            asExtension,
            multiValued,
            BadgeStep.ChangePrivateOnlyOwner,
            cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => journey.ChangePrivateOnlyOwnerAsync(cancellationToken));

        // Assert
        var privateError = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("mutability", privateError.ScimType);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ReplaceAsync_ImmutableOwnerAssignedForTheFirstTime_StoresItInANewRevisionWithoutReturningTheChild(
        bool asExtension,
        bool multiValued
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var journey = await BadgeJourney.ArrangeAsync(
            asExtension,
            multiValued,
            BadgeStep.AssignOwner,
            cancellationToken);

        // Act
        var assigned = await journey.AssignOwnerAsync(cancellationToken);

        // Assert
        Assert.Equal(journey.Unassigned.Revision + 1, assigned.Revision);
        Assert.DoesNotContain("fixture-one", assigned.Resource.GetRawText(), StringComparison.Ordinal);
    }

    private enum BadgeStep
    {
        Create,
        Repeat,
        Change,
        AddTokenToOwnerWithoutOne,
        OmitPrivateOnlyOwner,
        ChangePrivateOnlyOwner,
        AssignOwner,
    }

    private sealed class BadgeJourney : IAsyncDisposable
    {
        private readonly bool _asExtension;

        private readonly ScimSchemaDefinition _lockSchema;
        private readonly bool _multiValued;
        private readonly ScimResourceTypeDefinition _type;
        private readonly ScimPrivateVault _vault;
        private string _emptyId = string.Empty;

        private BadgeJourney(
            bool asExtension,
            bool multiValued,
            ScimPrivateVault vault
        )
        {
            _asExtension = asExtension;
            _multiValued = multiValued;
            _vault = vault;
            _lockSchema = new ScimSchemaDefinition(
                "urn:example:locked",
                "Locked",
                [
                    new ScimAttributeDefinition(
                        "badge",
                        ScimAttributeType.Complex,
                        multiValued: multiValued,
                        mutability: ScimMutability.Immutable,
                        subAttributes:
                        [
                            new ScimAttributeDefinition("label", ScimAttributeType.Text),
                            new ScimAttributeDefinition(
                                "token",
                                ScimAttributeType.Text,
                                caseExact: true,
                                mutability: ScimMutability.WriteOnly,
                                returned: ScimReturned.Never),
                        ]),
                ]);

            _type = asExtension
                ? new ScimResourceTypeDefinition(
                    "Warehouse",
                    "/Warehouses",
                    s_type.BaseSchema,
                    [new ScimSchemaExtension(_lockSchema, false)])
                : new ScimResourceTypeDefinition("Locked", "/Locked", _lockSchema);
        }

        internal ScimResourceSnapshot First
        {
            get => field ?? throw new InvalidOperationException("First is read before the scenario sets it.");
            private set;
        }

        internal byte[] FirstEnvelope { get; private set; } = [];

        internal ScimResourceSnapshot PrivateOnly
        {
            get => field ?? throw new InvalidOperationException("PrivateOnly is read before the scenario sets it.");
            private set;
        }

        internal ScimResourceSnapshot Unassigned
        {
            get => field ?? throw new InvalidOperationException("Unassigned is read before the scenario sets it.");
            private set;
        }

        public ValueTask DisposeAsync() => _vault.DisposeAsync();

        internal static async Task<BadgeJourney> ArrangeAsync(
            bool asExtension,
            bool multiValued,
            BadgeStep before,
            CancellationToken cancellationToken
        )
        {
            var journey = new BadgeJourney(
                asExtension,
                multiValued,
                await ScimPrivateVault.OpenAsync(cancellationToken));

            await journey.ReplayAsync(before, cancellationToken);

            return journey;
        }

        internal async Task<ScimResourceSnapshot> CreateFirstAsync(
            CancellationToken cancellationToken
        )
        {
            First = await _vault.Writer.CreateAsync(s_scope, _type, Input(BadgeWithToken), cancellationToken);
            FirstEnvelope = await _vault.EnvelopeAsync(cancellationToken);

            return First;
        }

        internal Task<ScimResourceSnapshot> ReplaceFirstAsync(
            string? badge,
            CancellationToken cancellationToken
        ) => ReplaceAsync(ScimSqliteInventory.IdOf(First), badge, cancellationToken);

        internal Task<ScimResourceSnapshot> AddTokenToOwnerWithoutOneAsync(
            CancellationToken cancellationToken
        ) => ReplaceAsync(_emptyId, """{"label":"B","token":"fixture-two"}""", cancellationToken);

        internal Task<ScimResourceSnapshot> OmitPrivateOnlyOwnerAsync(
            CancellationToken cancellationToken
        ) => ReplaceAsync(ScimSqliteInventory.IdOf(PrivateOnly), null, cancellationToken);

        internal Task<ScimResourceSnapshot> ChangePrivateOnlyOwnerAsync(
            CancellationToken cancellationToken
        ) => ReplaceAsync(
            ScimSqliteInventory.IdOf(PrivateOnly),
            """{"token":"fixture-different"}""",
            cancellationToken);

        internal Task<ScimResourceSnapshot> AssignOwnerAsync(
            CancellationToken cancellationToken
        ) => ReplaceAsync(ScimSqliteInventory.IdOf(Unassigned), BadgeWithToken, cancellationToken);

        internal Task<byte[]> EnvelopeAsync(
            CancellationToken cancellationToken
        ) => _vault.EnvelopeAsync(cancellationToken);

        internal Task<int> JournalCountAsync(
            CancellationToken cancellationToken
        ) => _vault.JournalCountAsync(cancellationToken);

        private async Task ReplayAsync(
            BadgeStep before,
            CancellationToken cancellationToken
        )
        {
            if (before == BadgeStep.Create)
            {
                return;
            }

            await CreateFirstAsync(cancellationToken);
            if (before == BadgeStep.Repeat)
            {
                return;
            }

            foreach (var same in new[] { BadgeWithToken, """{"label":"A"}""", null })
            {
                await ReplaceFirstAsync(same, cancellationToken);
            }

            if (before == BadgeStep.Change)
            {
                return;
            }

            foreach (var updated in new[]
                {
                    """{"label":"A","token":"fixture-two"}""", """{"label":"A","token":null}""",
                })
            {
                await ScimSqliteInventory.ArrangeRefusalAsync(() => ReplaceFirstAsync(updated, cancellationToken));
            }

            var empty = await _vault.Writer.CreateAsync(s_scope, _type, Input("""{"label":"B"}"""), cancellationToken);
            _emptyId = ScimSqliteInventory.IdOf(empty);
            if (before == BadgeStep.AddTokenToOwnerWithoutOne)
            {
                return;
            }

            await ScimSqliteInventory.ArrangeRefusalAsync(() => AddTokenToOwnerWithoutOneAsync(cancellationToken));
            PrivateOnly = await _vault.Writer.CreateAsync(
                s_scope,
                _type,
                Input("""{"token":"fixture-only"}"""),
                cancellationToken);

            if (before == BadgeStep.OmitPrivateOnlyOwner)
            {
                return;
            }

            await OmitPrivateOnlyOwnerAsync(cancellationToken);
            if (before == BadgeStep.ChangePrivateOnlyOwner)
            {
                return;
            }

            await ScimSqliteInventory.ArrangeRefusalAsync(() => ChangePrivateOnlyOwnerAsync(cancellationToken));
            Unassigned = await _vault.Writer.CreateAsync(s_scope, _type, Input(null), cancellationToken);
        }

        private Task<ScimResourceSnapshot> ReplaceAsync(
            string id,
            string? badge,
            CancellationToken cancellationToken
        ) => _vault.Writer.ReplaceAsync(s_scope, _type, id, Input(badge), null, cancellationToken);

        private ScimResourceInput Input(
            string? badge
        )
        {
            var fields = _asExtension
                ? new JsonObject { ["schemas"] = new JsonArray(_type.BaseSchema.Id, _lockSchema.Id) }
                : new JsonObject { ["schemas"] = new JsonArray(_type.BaseSchema.Id) };

            if (badge is not null)
            {
                var parent = fields;
                if (_asExtension)
                {
                    parent = [];
                    fields[_lockSchema.Id] = parent;
                }

                var value = JsonNode.Parse(badge);
                parent["badge"] = _multiValued
                    ? new JsonArray(value)
                    : value;
            }

            return ScimResourceInputValidator.Parse(JsonSerializer.SerializeToUtf8Bytes(fields), _type);
        }
    }
}
