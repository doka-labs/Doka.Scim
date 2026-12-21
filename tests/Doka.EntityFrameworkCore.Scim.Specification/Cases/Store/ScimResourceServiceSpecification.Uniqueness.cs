using System.Text.Json.Nodes;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimResourceServiceSpecification<TServer>
{
    [Theory]
    [DatabaseLines(ScimAttributeType.Boolean)]
    [DatabaseLines(ScimAttributeType.Binary)]
    [DatabaseLines(ScimAttributeType.DateTime)]
    public async Task ScimAttributeDefinition_UniquenessOnASimpleTypeWithoutIt_ThrowsForTheUniquenessArgument(
        int databaseLevel,
        int efLevel,
        ScimAttributeType kind
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);

        // Act
        var error = Record.Exception(() => new ScimAttributeDefinition(
            "identifier",
            kind,
            uniqueness: ScimUniqueness.Server));

        // Assert
        Assert.Equal(
            "uniqueness",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }

    [Theory]
    [DatabaseLines]
    public async Task ScimAttributeDefinition_UniquenessOnAComplexType_ThrowsForTheUniquenessArgument(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);

        // Act
        var error = Record.Exception(() => new ScimAttributeDefinition(
            "identifier",
            ScimAttributeType.Complex,
            uniqueness: ScimUniqueness.Server,
            subAttributes: [new ScimAttributeDefinition("label", ScimAttributeType.Text)]));

        // Assert
        Assert.Equal(
            "uniqueness",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }

    [Theory]
    [DatabaseLines(ScimAttributeType.Text, "\"Alpha\"", "\"ALPHA\"")]
    [DatabaseLines(ScimAttributeType.WholeNumber, "-5", "-5")]
    [DatabaseLines(ScimAttributeType.FractionalNumber, "1.50", "1.500")]
    [DatabaseLines(ScimAttributeType.Reference, "\"https://EXAMPLE.test/a\"", "\"https://example.test/a\"")]
    public async Task CreateAsync_ValueEqualUnderItsTypeComparison_Returns409(
        int databaseLevel,
        int efLevel,
        ScimAttributeType kind,
        string first,
        string equal
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var type = UniqueAsset(kind);
        await lab.Store.CreateAsync(
            ScimResourceServiceValues.ServiceBase,
            type,
            UniqueValue(type, first),
            TestCancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => lab.Store.CreateAsync(
            ScimResourceServiceValues.ServiceBase,
            type,
            UniqueValue(type, equal),
            TestCancellationToken));

        // Assert
        Assert.Equal(
            409,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines(ScimAttributeType.Text, "\"Alpha\"", "\"different\"")]
    [DatabaseLines(ScimAttributeType.WholeNumber, "-5", "5")]
    [DatabaseLines(ScimAttributeType.FractionalNumber, "1.50", "1.6")]
    [DatabaseLines(ScimAttributeType.Reference, "\"https://EXAMPLE.test/a\"", "\"https://example.test/b\"")]
    public async Task CreateAsync_ValueDistinctUnderItsTypeComparison_CreatesIt(
        int databaseLevel,
        int efLevel,
        ScimAttributeType kind,
        string first,
        string distinct
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var type = UniqueAsset(kind);
        await lab.Store.CreateAsync(
            ScimResourceServiceValues.ServiceBase,
            type,
            UniqueValue(type, first),
            TestCancellationToken);

        // Act
        await lab.Store.CreateAsync(
            ScimResourceServiceValues.ServiceBase,
            type,
            UniqueValue(type, distinct),
            TestCancellationToken);

        // Assert
        Assert.Equal(
            2,
            await lab
                .Db
                .Set<ScimResourceRecord>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_ChildCodeEqualInAnotherResourcesList_ReturnsAUniquenessConflict(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        await lab.Store.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.TaggedAsset,
            TaggedAsset("""{"schemas":["urn:example:Asset"],"tags":[{"code":"abc"},{"code":"ABC"}]}"""),
            TestCancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => lab.Store.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.TaggedAsset,
            TaggedAsset("""{"schemas":["urn:example:Asset"],"tags":[{"code":"Abc","display":"other"}]}"""),
            TestCancellationToken));

        // Assert
        Assert.Equal(
            "uniqueness",
            Assert.IsType<ScimProtocolException>(error)
                .ScimType);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_ChildCodeOnTheTopLevelPath_CreatesIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        await lab.Store.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.TaggedAsset,
            TaggedAsset("""{"schemas":["urn:example:Asset"],"tags":[{"code":"abc"},{"code":"ABC"}]}"""),
            TestCancellationToken);

        // Act
        await lab.Store.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.TaggedAsset,
            TaggedAsset("""{"schemas":["urn:example:Asset"],"code":"abc"}"""),
            TestCancellationToken);

        // Assert
        Assert.Equal(
            2,
            await lab
                .Db
                .Set<ScimResourceRecord>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_ServerUniqueCodeEqualIgnoringCaseInTheSameSource_ReturnsAUniquenessConflict(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        await lab.Store.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.UniqueBadge,
            UniqueBadge("Alpha", 1),
            TestCancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => lab.Store.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.UniqueBadge,
            UniqueBadge("ALPHA", 2),
            TestCancellationToken));

        // Assert
        var conflict = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal(409, conflict.Status);
        Assert.Equal("uniqueness", conflict.ScimType);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_GlobalSerialInAnotherSource_Returns409(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        await lab.Store.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.UniqueBadge,
            UniqueBadge("Alpha", 1),
            TestCancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => lab.Store.CreateAsync(
            ScimResourceServiceValues.SecondSource,
            ScimResourceServiceValues.UniqueBadge,
            UniqueBadge("Another", 1),
            TestCancellationToken));

        // Assert
        Assert.Equal(
            409,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_ServerUniqueCodeInAnotherSource_CreatesIt(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        await lab.Store.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.UniqueBadge,
            UniqueBadge("Alpha", 1),
            TestCancellationToken);

        // Act
        await lab.Store.CreateAsync(
            ScimResourceServiceValues.SecondSource,
            ScimResourceServiceValues.UniqueBadge,
            UniqueBadge("Alpha", 2),
            TestCancellationToken);

        // Assert
        Assert.Equal(
            2,
            await lab
                .Db
                .Set<ScimResourceRecord>()
                .CountAsync(TestCancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task ReplaceAsync_SerialClaimedByAnotherSource_Returns409AndKeepsTheRevision(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var id = await ArrangeClaimedSerialAsync(lab);

        // Act
        var error = await Record.ExceptionAsync(() => lab.Store.ReplaceAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.UniqueBadge,
            id,
            UniqueBadge("Renamed", 2),
            null,
            TestCancellationToken));

        // Assert
        Assert.Equal(
            409,
            Assert.IsType<ScimProtocolException>(error)
                .Status);

        var current = await lab.Store.GetAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.UniqueBadge,
            id,
            TestCancellationToken);

        Assert.NotNull(current);
        Assert.Equal(1, current.Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_CodeOfAResourceWhoseReplacementFailed_StillReturns409(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var id = await ArrangeClaimedSerialAsync(lab);
        await RequireFailureAsync(() => lab.Store.ReplaceAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.UniqueBadge,
            id,
            UniqueBadge("Renamed", 2),
            null,
            TestCancellationToken));

        // Act
        var error = await Record.ExceptionAsync(() => lab.Store.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.UniqueBadge,
            UniqueBadge("ALPHA", 3),
            TestCancellationToken));

        // Assert
        Assert.Equal(
            409,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_ClaimsReleasedByAReplacement_ReusesThem(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var id = await ArrangeClaimedSerialAsync(lab);
        await lab.Store.ReplaceAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.UniqueBadge,
            id,
            UniqueBadge("Renamed", 4),
            null,
            TestCancellationToken);

        // Act
        var created = await lab.Store.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.UniqueBadge,
            UniqueBadge("ALPHA", 1),
            TestCancellationToken);

        // Assert
        Assert.NotEqual(id, Id(created));
    }

    [Theory]
    [DatabaseLines]
    public async Task CreateAsync_ClaimsReleasedByADeletion_ReusesThem(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        await using var lab = await CreateLabAsync(databaseLevel, efLevel);
        var id = await ArrangeClaimedSerialAsync(lab);
        await lab.Store.ReplaceAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.UniqueBadge,
            id,
            UniqueBadge("Renamed", 4),
            null,
            TestCancellationToken);

        await lab.Store.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.UniqueBadge,
            UniqueBadge("ALPHA", 1),
            TestCancellationToken);

        await lab.Store.DeleteAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.UniqueBadge,
            id,
            null,
            TestCancellationToken);

        // Act
        await lab.Store.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.UniqueBadge,
            UniqueBadge("Renamed", 4),
            TestCancellationToken);

        // Assert
        Assert.Equal(
            3,
            await lab
                .Db
                .Set<ScimResourceRecord>()
                .CountAsync(TestCancellationToken));
    }

    /// <summary>A type whose only field is unique and of the given kind; references name an external target.</summary>
    private static ScimResourceTypeDefinition UniqueAsset(
        ScimAttributeType kind
    )
    {
        string[]? referenceTypes = kind == ScimAttributeType.Reference
            ? ["external"]
            : null;

        var field = new ScimAttributeDefinition(
            "identifier",
            kind,
            uniqueness: ScimUniqueness.Server,
            referenceTypes: referenceTypes);

        return new ScimResourceTypeDefinition(
            "Asset",
            "/Assets",
            new ScimSchemaDefinition("urn:example:Asset", "Asset", [field]));
    }

    private static ScimResourceInput UniqueValue(
        ScimResourceTypeDefinition type,
        string value
    ) => ScimResourceInputValidator.Parse(
        Encoding.UTF8.GetBytes("""{"schemas":["urn:example:Asset"],"identifier":""" + value + "}"),
        type);

    private static ScimResourceInput TaggedAsset(
        string json
    ) => ScimResourceInputValidator.Parse(Encoding.UTF8.GetBytes(json), ScimResourceServiceValues.TaggedAsset);

    private static ScimResourceInput UniqueBadge(
        string code,
        int serial
    )
    {
        var body = new JsonObject
        {
            ["schemas"] =
                new JsonArray(
                    ScimResourceServiceValues.UniqueBadge.BaseSchema.Id,
                    ScimResourceServiceValues.UniqueLabels.Id),
            ["label"] = code,
            [ScimResourceServiceValues.UniqueLabels.Id] = new JsonObject
            {
                ["codes"] = new JsonArray(code),
                ["serial"] = serial,
            },
        };

        return ScimResourceInputValidator.Parse(
            JsonSerializer.SerializeToUtf8Bytes(body),
            ScimResourceServiceValues.UniqueBadge);
    }

    /// <summary>
    /// Creates the badge Alpha with serial 1, lets the second source fail on that serial and then claim Alpha with
    /// serial 2, and returns the id of the first badge.
    /// </summary>
    private static async Task<string> ArrangeClaimedSerialAsync(
        ServiceLab lab
    )
    {
        var first = await lab.Store.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.UniqueBadge,
            UniqueBadge("Alpha", 1),
            TestCancellationToken);

        await RequireFailureAsync(() => lab.Store.CreateAsync(
            ScimResourceServiceValues.Shared.Scope,
            ScimResourceServiceValues.UniqueBadge,
            UniqueBadge("ALPHA", 2),
            TestCancellationToken));

        await RequireFailureAsync(() => lab.Store.CreateAsync(
            ScimResourceServiceValues.SecondSource,
            ScimResourceServiceValues.UniqueBadge,
            UniqueBadge("Another", 1),
            TestCancellationToken));

        await lab.Store.CreateAsync(
            ScimResourceServiceValues.SecondSource,
            ScimResourceServiceValues.UniqueBadge,
            UniqueBadge("Alpha", 2),
            TestCancellationToken);

        return Id(first);
    }
}
