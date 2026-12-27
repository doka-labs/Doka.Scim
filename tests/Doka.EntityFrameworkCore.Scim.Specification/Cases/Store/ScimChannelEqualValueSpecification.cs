namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     A value that equals the stored one by the characteristics of its attribute is no change. A channel that may
///     not write the field, or that has a lower rank, sends it without an error and without an effect, also next to
///     a change it may make.
/// </summary>
public abstract partial class ScimChannelEqualValueSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string Tags = """["one","two","two"]""";

    protected ScimChannelEqualValueSpecification(
        TServer server
    ) : base(server) { }

    [Theory]
    [DatabaseLines("label", "\"Caf\u00e9\"", "\"CAFE\u0301\"", "put")]
    [DatabaseLines("label", "\"Caf\u00e9\"", "\"CAFE\u0301\"", "replace")]
    [DatabaseLines("instant", "\"2026-01-01T00:00:00Z\"", "\"2026-01-01T01:00:00+01:00\"", "put")]
    [DatabaseLines("instant", "\"2026-01-01T00:00:00Z\"", "\"2026-01-01T01:00:00+01:00\"", "replace")]
    [DatabaseLines("instant", "\"2026-01-01T00:00:00Z\"", "\"2026-01-01T01:00:00+01:00\"", "replace-object")]
    [DatabaseLines("instant", "\"2026-01-01T00:00:00Z\"", "\"2026-01-01T01:00:00+01:00\"", "add")]
    [DatabaseLines("instant", "\"2026-01-01T00:00:00Z\"", "\"2026-01-01T01:00:00+01:00\"", "add-object")]
    [DatabaseLines("link", "\"https://example.com/a\"", "\"HTTPS://EXAMPLE.com:443/a\"", "put")]
    [DatabaseLines("link", "\"https://example.com/a\"", "\"HTTPS://EXAMPLE.com:443/a\"", "replace")]
    [DatabaseLines("data", "\"+/8=\"", "\"+/8\"", "put")]
    [DatabaseLines("data", "\"+/8=\"", "\"+/8\"", "replace")]
    [DatabaseLines("weight", "1.0", "1.00", "put")]
    [DatabaseLines("weight", "1.0", "1.00", "replace")]
    [DatabaseLines("tags", Tags, "[\"TWO\",\"one\",\"two\"]", "put")]
    [DatabaseLines("tags", Tags, "[\"TWO\",\"one\",\"two\"]", "replace")]
    public async Task WriteAsync_LowerRankSendsAnEqualValueNextToAnotherChange_KeepsTheStoredValueAndItsOrigin(
        int databaseLevel,
        int efLevel,
        string field,
        string stored,
        string sent,
        string form
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Ranked(field);
        var scim = ScimChannelHarness.Scope(fields, "scim");
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(
                host,
                scim,
                User(field, stored),
                cancellationToken,
                ScimEqualValueResource.Type));

        // Act
        var answer = await WriteAsync(
            host,
            ScimChannelHarness.Scope(fields, "file"),
            id,
            form,
            field,
            sent,
            cancellationToken);

        // Assert
        var read = await ScimChannelHarness.GetAsync(host, scim, id, cancellationToken, ScimEqualValueResource.Type);
        Assert.Equal((stored, stored), (Raw(answer, field), Raw(read, field)));
        Assert.Equal("\"changed\"", Raw(read, "note"));
        var origins = await ScimChannelHarness.OriginsAsync(host, scim, id, cancellationToken);
        Assert.Contains(origins, origin => origin.EndsWith(field + "=scim", StringComparison.Ordinal));
        Assert.Contains(origins, origin => origin.EndsWith("note=file", StringComparison.Ordinal));
    }

    [Theory]
    [DatabaseLines("label", "\"Caf\u00e9\"", "\"CAFE\u0301\"")]
    [DatabaseLines("weight", "1.0", "1.00")]
    [DatabaseLines("tags", Tags, "[\"TWO\",\"one\",\"two\"]")]
    public async Task ReplaceAsync_LowerRankSendsOnlyAnEqualValue_WritesNothing(
        int databaseLevel,
        int efLevel,
        string field,
        string stored,
        string sent
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Ranked(field);
        var scim = ScimChannelHarness.Scope(fields, "scim");
        var created = await ScimChannelHarness.CreateAsync(
            host,
            scim,
            User(field, stored),
            cancellationToken,
            ScimEqualValueResource.Type);

        var before = await ScimChannelHarness.GetAsync(
            host,
            scim,
            ScimChannelHarness.Id(created),
            cancellationToken,
            ScimEqualValueResource.Type);

        // Act
        await ScimChannelHarness.ReplaceAsync(
            host,
            ScimChannelHarness.Scope(fields, "file"),
            ScimChannelHarness.Id(created),
            User(field, sent),
            cancellationToken,
            ScimEqualValueResource.Type);

        // Assert
        var after = await ScimChannelHarness.GetAsync(
            host,
            scim,
            ScimChannelHarness.Id(created),
            cancellationToken,
            ScimEqualValueResource.Type);

        Assert.Equal(before.Resource.GetRawText(), after.Resource.GetRawText());
    }

    [Theory]
    [DatabaseLines("code", "\"Caf\u00e9\"", "\"Cafe\u0301\"")]
    [DatabaseLines("code", "\"Abc\"", "\"ABC\"")]
    [DatabaseLines("instant", "\"2026-01-01T00:00:00Z\"", "\"2026-01-01T00:00:00+01:00\"")]
    [DatabaseLines("weight", "1.0", "1.01")]
    [DatabaseLines("tags", Tags, "[\"one\",\"one\",\"two\"]")]
    [DatabaseLines("tags", Tags, "[\"one\",\"two\"]")]
    public async Task ReplaceAsync_LowerRankSendsADifferentValue_RejectsWith403AndKeepsTheValue(
        int databaseLevel,
        int efLevel,
        string field,
        string stored,
        string sent
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Ranked(field);
        var scim = ScimChannelHarness.Scope(fields, "scim");
        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(
                host,
                scim,
                User(field, stored),
                cancellationToken,
                ScimEqualValueResource.Type));

        // Act
        var failure = await Record.ExceptionAsync(() => ScimChannelHarness.ReplaceAsync(
            host,
            ScimChannelHarness.Scope(fields, "file"),
            id,
            User(field, sent),
            cancellationToken,
            ScimEqualValueResource.Type));

        // Assert
        Assert.IsType<ScimChannelRankRefusal>(failure);
        var read = await ScimChannelHarness.GetAsync(host, scim, id, cancellationToken, ScimEqualValueResource.Type);
        Assert.Equal(stored, Raw(read, field));
    }

    [Theory]
    [DatabaseLines("same")]
    [DatabaseLines("higher")]
    public async Task ReplaceAsync_EqualOrHigherRankSendsAnotherSpelling_StoresItAndTakesTheOrigin(
        int databaseLevel,
        int efLevel,
        string rank
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = new ScimTestChannelFields(types: [ScimEqualValueResource.Type, ScimIdentityResourceTypes.Group])
            .With("first", ["*"], (ScimEqualValueResource.Extension + ":label", 1))
            .With(
                "second",
                ["*"],
                (ScimEqualValueResource.Extension + ":label", rank == "same"
                    ? 1
                    : 2));

        var id = ScimChannelHarness.Id(
            await ScimChannelHarness.CreateAsync(
                host,
                ScimChannelHarness.Scope(fields, "first"),
                User("label", "\"Sales\""),
                cancellationToken,
                ScimEqualValueResource.Type));

        // Act
        var second = ScimChannelHarness.Scope(fields, "second");
        await ScimChannelHarness.ReplaceAsync(
            host,
            second,
            id,
            User("label", "\"SALES\""),
            cancellationToken,
            ScimEqualValueResource.Type);

        // Assert
        var read = await ScimChannelHarness.GetAsync(host, second, id, cancellationToken, ScimEqualValueResource.Type);
        Assert.Equal("\"SALES\"", Raw(read, "label"));
        Assert.Contains(
            await ScimChannelHarness.OriginsAsync(host, second, id, cancellationToken),
            origin => origin.EndsWith("label=second", StringComparison.Ordinal));
    }

    private static ScimTestChannelFields Ranked(
        string field
    ) => new ScimTestChannelFields(types: [ScimEqualValueResource.Type, ScimIdentityResourceTypes.Group])
        .With("scim", ["*"], (ScimEqualValueResource.Extension + ":" + field, 2))
        .With("file", ["*"], (ScimEqualValueResource.Extension + ":" + field, 1));

    private static Task<ScimResourceSnapshot> WriteAsync(
        ScimAdapterHost host,
        ScimProvisioningScope scope,
        string id,
        string form,
        string field,
        string value,
        CancellationToken cancellationToken
    )
    {
        const string note = "\"changed\"";
        if (form == "put")
        {
            return ScimChannelHarness.ReplaceAsync(
                host,
                scope,
                id,
                User(field, value, note),
                cancellationToken,
                ScimEqualValueResource.Type);
        }

        var operation = form
            .Split('-')[0];

        var operations = form.EndsWith("-object", StringComparison.Ordinal)
            ? $$$"""
            {"op":"{{{operation}}}","value":
            {"{{{ScimEqualValueResource.Extension}}}":{"{{{field}}}":{{{value}}},"note":{{{note}}} } } }
            """
            : $$"""
            {"op":"{{operation}}","path":"{{ScimEqualValueResource.Extension}}:{{field}}","value":{{value}}},
            {"op":"replace","path":"{{ScimEqualValueResource.Extension}}:note","value":{{note}}}
            """;

        return ScimChannelHarness.PatchAsync(
            host,
            scope,
            id,
            $$"""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{{operations}}]}""",
            cancellationToken,
            ScimEqualValueResource.Type);
    }

    private static string User(
        string field,
        string value,
        string? note = null
    )
    {
        var extra = note is null
            ? string.Empty
            : ",\"note\":" + note;

        return $$$"""
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User","{{{ScimEqualValueResource.Extension}}}"],
            "userName":"alice",
            "{{{ScimEqualValueResource.Extension}}}":{"{{{field}}}":{{{value}}}{{{extra}}}}}
            """;
    }

    /// <summary>Reads the JSON text of an extension field with its characters unescaped.</summary>
    private static string Raw(
        ScimResourceSnapshot snapshot,
        string field
    )
    {
        var value = snapshot
            .Resource
            .GetProperty(ScimEqualValueResource.Extension)
            .GetProperty(field);

        return JsonSerializer.Serialize(value, ScimEqualValueResource.Readable);
    }
}
