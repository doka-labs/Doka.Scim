namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimChannelTypeValueSpecification<TServer>
{
    private const string PrimaryOther = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice","emails":[
        {"type":"other","value":"a@other.example","primary":true},{"type":"work","value":"a@work.example"},
        {"type":"home","value":"a@home.example"}]}
        """;

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_ChannelMarkingItsElementPrimary_ClearsPrimaryOnTheHiddenElement(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var id = await CreateAsync(host, fields, PrimaryOther, cancellationToken);

        // Act
        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "w"),
            id,
            Operation("replace", Work + ".primary", "true"),
            cancellationToken);

        // Assert
        Assert.Equal(["work"], await PrimariesAsync(host, fields, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_ChannelMarkingItsElementPrimary_ChangesTheVersionOfTheHiddenTypesReader(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var id = await CreateAsync(host, fields, PrimaryOther, cancellationToken);
        var o = ScimChannelHarness.Scope(fields, "o");
        var before = await ScimChannelHarness.GetAsync(host, o, id, cancellationToken);

        // Act
        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "w"),
            id,
            Operation("replace", Work + ".primary", "true"),
            cancellationToken);

        // Assert
        var after = await ScimChannelHarness.GetAsync(host, o, id, cancellationToken);
        Assert.NotEqual(before.Revision, after.Revision);
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_ChannelMarkingAReadOnlyTypeValuePrimary_RejectsWith403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var id = await CreateAsync(host, fields, PrimaryOther, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "r"),
            id,
            Operation("replace", Home + ".primary", "true"),
            cancellationToken));

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.Forbidden,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);

        Assert.Equal(["other"], await PrimariesAsync(host, fields, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_ChangingAnElementToATypeTheChannelMayNotWrite_RejectsWith403(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var id = await CreateAsync(host, fields, Alice, cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "w"),
            id,
            Operation("replace", Work + ".type", "\"other\""),
            cancellationToken));

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.Forbidden,
            Assert.IsType<ScimProtocolException>(failure)
                .Status);

        Assert.Equal(
            ["home=a@home.example", "other=a@other.example", "work=a@work.example"],
            await StoredAsync(host, fields, id, cancellationToken));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_ElementTypeInAnotherCase_StoresTheCanonicalTypeSpelling(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        var id = await CreateAsync(host, fields, Alice, cancellationToken);

        // Act
        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "w"),
            id,
            Operation("replace", Work + ".type", "\"WORK\""),
            cancellationToken);

        // Assert
        // WHY: The type matches the canonical value work except for case, so the store keeps its canonical
        // spelling (D-023).
        Assert.Equal(
            ["home=a@home.example", "other=a@other.example", "work=a@work.example"],
            await StoredAsync(host, fields, id, cancellationToken));
    }

    /// <summary>Reads the types of the stored emails marked primary, in ordinal order.</summary>
    private static async Task<string[]> PrimariesAsync(
        ScimAdapterHost host,
        ScimTestChannelFields fields,
        string id,
        CancellationToken cancellationToken
    )
    {
        var stored = await ScimChannelHarness.GetAsync(
            host,
            ScimChannelHarness.Scope(fields, "all"),
            id,
            cancellationToken);

        return stored
            .Resource
            .GetProperty("emails")
            .EnumerateArray()
            .Where(email => email.TryGetProperty("primary", out var primary) && primary.GetBoolean())
            .Select(email => email
                    .GetProperty("type")
                    .GetString()
                ?? string.Empty)
            .Order(StringComparer.Ordinal)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }
}
