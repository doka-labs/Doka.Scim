using Doka.Scim.Protocol.Conditions;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>
///     A channel granted elements of one type value of a multi-valued attribute sees, writes and finds only those
///     elements; elements of other types do not exist for it.
/// </summary>
public abstract partial class ScimChannelTypeValueSpecification<TServer> : ScimDatabaseSpecification<TServer>
    where TServer : IScimDatabaseServer
{
    private const string Work = "emails[type eq \"work\"]";
    private const string Home = "emails[type eq \"home\"]";
    private const string Other = "emails[type eq \"other\"]";

    private const string Alice = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice","emails":[
        {"type":"other","value":"a@other.example"},{"type":"work","value":"a@work.example"},
        {"type":"home","value":"a@home.example"}]}
        """;

    protected ScimChannelTypeValueSpecification(
        TServer server
    ) : base(server) { }

    /// <summary>
    ///     Channel all reads and writes every field; channel w reads and writes work emails; channel r also reads
    ///     home emails; channel o reads and writes other emails; channel g reads direct group memberships.
    /// </summary>
    private static ScimTestChannelFields Fields() => new ScimTestChannelFields()
        .With("all", ["*"])
        .WithGrants("w", ["userName", Work], [Work])
        .WithGrants("r", ["userName", Work, Home], [Work])
        .WithGrants("o", ["userName", Other], [Other])
        .WithGrants("g", ["userName", "groups[type eq \"direct\"]"], []);

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_ChannelGrantedOneTypeValue_ReturnsOnlyTheElementsOfThatType(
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
        var read = await ScimChannelHarness.GetAsync(
            host,
            ScimChannelHarness.Scope(fields, "w"),
            id,
            cancellationToken);

        // Assert
        Assert.Equal(["work=a@work.example"], Emails(read.Resource));
    }

    [Theory]
    [DatabaseLines]
    public async Task GetAsync_ChannelGrantedEveryField_ReturnsTheElementsOfEveryType(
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
        var emails = await StoredAsync(host, fields, id, cancellationToken);

        // Assert
        Assert.Equal(["home=a@home.example", "other=a@other.example", "work=a@work.example"], emails);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_GetOfAChannelGrantedOneTypeValue_AnswersWithoutTheOtherTypes(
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
        var outcome = await ScimChannelHarness.ExecuteAsync(
            host,
            ScimChannelHarness.Scope(fields, "r"),
            ScimHttpMethods.Get,
            id,
            string.Empty,
            ScimConditionFields.None,
            cancellationToken);

        // Assert
        Assert.Equal(ScimHttpStatusCodes.Ok, outcome.Status);
        var representation = Assert.IsType<ScimSelectedRepresentation>(outcome.Representation);
        using var document = JsonDocument.Parse(representation.Body);
        Assert.Equal(["home=a@home.example", "work=a@work.example"], Emails(document.RootElement));
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_GetOfChannelsGrantedDifferentTypeValues_AnswersWithDifferentEntityTags(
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
        var work = await TagAsync(host, fields, "w", id, cancellationToken);
        var other = await TagAsync(host, fields, "o", id, cancellationToken);

        // Assert
        Assert.NotEqual(work, other);
    }

    [Theory]
    [DatabaseLines]
    public async Task ExecuteAsync_RepeatedGetOfOneChannel_AnswersWithTheSameEntityTag(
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
        var first = await TagAsync(host, fields, "w", id, cancellationToken);
        var second = await TagAsync(host, fields, "w", id, cancellationToken);

        // Assert
        Assert.Equal(first, second);
    }

    [Theory]
    [DatabaseLines]
    public async Task SearchAsync_ResultsOfAChannelGrantedOneTypeValue_CarryOnlyTheElementsOfThatType(
        int databaseLevel,
        int efLevel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, cancellationToken);
        await using var host = await ScimAdapterHost.StartAsync(database, cancellationToken);
        var fields = Fields();
        await CreateAsync(host, fields, Alice, cancellationToken);

        // Act
        var users = await ScimChannelHarness.SearchUsersAsync(
            host,
            ScimChannelHarness.Scope(fields, "w"),
            "userName eq \"alice\"",
            null,
            "emails",
            cancellationToken);

        // Assert
        Assert.Equal(["work=a@work.example"], Emails(Assert.Single(users)));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_ElementOfAnotherChannelsType_KeepsTheVersionOfTheChannel(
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
        var w = ScimChannelHarness.Scope(fields, "w");
        var before = await ScimChannelHarness.GetAsync(host, w, id, cancellationToken);

        // Act
        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "o"),
            id,
            Operation("replace", Other + ".value", "\"b@other.example\""),
            cancellationToken);

        // Assert
        var after = await ScimChannelHarness.GetAsync(host, w, id, cancellationToken);
        Assert.Equal(before.Revision, after.Revision);
        Assert.Equal(ScimChannelHarness.Meta(before, "version"), ScimChannelHarness.Meta(after, "version"));
    }

    [Theory]
    [DatabaseLines]
    public async Task PatchAsync_ElementOfTheChannelsType_ChangesTheVersionOfTheChannel(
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
        var w = ScimChannelHarness.Scope(fields, "w");
        var before = await ScimChannelHarness.GetAsync(host, w, id, cancellationToken);

        // Act
        await ScimChannelHarness.PatchAsync(
            host,
            ScimChannelHarness.Scope(fields, "all"),
            id,
            Operation("replace", Work + ".value", "\"b@work.example\""),
            cancellationToken);

        // Assert
        var after = await ScimChannelHarness.GetAsync(host, w, id, cancellationToken);
        Assert.NotEqual(before.Revision, after.Revision);
    }

    private static async Task<string> TagAsync(
        ScimAdapterHost host,
        ScimTestChannelFields fields,
        string channel,
        string id,
        CancellationToken cancellationToken
    )
    {
        var outcome = await ScimChannelHarness.ExecuteAsync(
            host,
            ScimChannelHarness.Scope(fields, channel),
            ScimHttpMethods.Get,
            id,
            string.Empty,
            ScimConditionFields.None,
            cancellationToken);

        return Assert.IsType<ScimSelectedRepresentation>(outcome.Representation)
            .EntityTag;
    }

    private static async Task<string> CreateAsync(
        ScimAdapterHost host,
        ScimTestChannelFields fields,
        string body,
        CancellationToken cancellationToken
    ) => ScimChannelHarness.Id(
        await ScimChannelHarness.CreateAsync(host, ScimChannelHarness.Scope(fields, "all"), body, cancellationToken));

    /// <summary>Reads the stored emails of a user as type and value, in ordinal order.</summary>
    private static async Task<string[]> StoredAsync(
        ScimAdapterHost host,
        ScimTestChannelFields fields,
        string id,
        CancellationToken cancellationToken
    ) => Emails(
        (await ScimChannelHarness.GetAsync(host, ScimChannelHarness.Scope(fields, "all"), id, cancellationToken))
        .Resource);

    private static string[] Emails(
        JsonElement resource
    ) => resource.TryGetProperty("emails", out var emails)
        ? emails
            .EnumerateArray()
            .Select(email => email
                    .GetProperty("type")
                    .GetString()
                + "="
                + email
                    .GetProperty("value")
                    .GetString())
            .Order(StringComparer.Ordinal)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray()
        : [];

    private static string Operation(
        string op,
        string path,
        string value
    ) => $$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"{{op}}","path":"{{path.Replace("\"", "\\\"", StringComparison.Ordinal)}}",
        "value":{{value}}}]}
        """;

    private static string Removal(
        string path
    ) => $$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
        "Operations":[{"op":"remove","path":"{{path.Replace("\"", "\\\"", StringComparison.Ordinal)}}"}]}
        """;
}
