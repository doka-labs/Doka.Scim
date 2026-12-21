namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string PeopleHr = "https://schemas.example/people,hr";
    private const string EscapedPeopleHr = "https://schemas.example/people%2Chr";
    private const string ShortSchema = "urn:example:short";
    private const string RightSchema = "urn:example:right";
    private const string JoinedSchema = ShortSchema + ":left," + RightSchema;

    private const string CommaRecords = "/comma/Records";
    private const string CommaActor = "cache";
    private const string PeopleHrCode = PeopleHr + ":code";
    private static readonly string[] s_commaSearchSchemas = ["urn:ietf:params:scim:api:messages:2.0:SearchRequest"];

    private static readonly ScimResourceTypeDefinition s_personRecord = new(
        "PersonRecord",
        "/Records",
        new ScimSchemaDefinition(
            "urn:example:record",
            "Record",
            [new ScimAttributeDefinition("label", ScimAttributeType.Text)]),
        [
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    PeopleHr,
                    "HumanResources",
                    [
                        new ScimAttributeDefinition("code", ScimAttributeType.Text),
                        new ScimAttributeDefinition("office", ScimAttributeType.Text),
                    ]),
                false),
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    EscapedPeopleHr,
                    "EscapedPeople",
                    [new ScimAttributeDefinition("code", ScimAttributeType.Text)]),
                false),
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    ShortSchema,
                    "Short",
                    [new ScimAttributeDefinition("left", ScimAttributeType.Text)]),
                false),
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    RightSchema,
                    "Right",
                    [new ScimAttributeDefinition("label", ScimAttributeType.Text)]),
                false),
            new ScimSchemaExtension(
                new ScimSchemaDefinition(
                    JoinedSchema,
                    "Joined",
                    [new ScimAttributeDefinition("label", ScimAttributeType.Text)]),
                false),
        ]);

    [Fact]
    public async Task GetRecord_RawCommaBetweenExtensionPaths_ProjectsBothPaths()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateJoinedSchemaRecordAsync(cancellationToken);

        // Act
        using var separated = await SendAsync(
            HttpMethod.Get,
            path + Uri.EscapeDataString(ShortSchema + ":left") + "," + Uri.EscapeDataString(RightSchema + ":label"),
            CommaActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, separated.StatusCode);
        using var two = await ReadAsync(separated, cancellationToken);
        Assert.Equal(
            "first",
            two
                .RootElement
                .GetProperty(ShortSchema)
                .GetProperty("left")
                .GetString());

        Assert.Equal(
            "second",
            two
                .RootElement
                .GetProperty(RightSchema)
                .GetProperty("label")
                .GetString());

        Assert.False(two.RootElement.TryGetProperty(JoinedSchema, out _));
    }

    [Fact]
    public async Task GetRecord_EncodedCommaBetweenExtensionPaths_ProjectsTheJoinedSchema()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreateJoinedSchemaRecordAsync(cancellationToken);

        // Act
        using var combined = await SendAsync(
            HttpMethod.Get,
            path + Uri.EscapeDataString(ShortSchema + ":left") + "%2C" + Uri.EscapeDataString(RightSchema + ":label"),
            CommaActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, combined.StatusCode);
        using var one = await ReadAsync(combined, cancellationToken);
        Assert.Equal(
            "joined",
            one
                .RootElement
                .GetProperty(JoinedSchema)
                .GetProperty("label")
                .GetString());

        Assert.False(one.RootElement.TryGetProperty(ShortSchema, out _));
        Assert.False(one.RootElement.TryGetProperty(RightSchema, out _));
    }

    [Theory]
    [InlineData(false, "code", "A")]
    [InlineData(true, "office", "Berlin")]
    public async Task GetRecord_CommaInSchemaIdProjection_ProjectsTheSelectedExtensionAttribute(
        bool exclude,
        string member,
        string value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreatePeopleRecordAsync(cancellationToken);

        // Act
        using var get = await SendAsync(
            HttpMethod.Get,
            path + CommaProjectionQuery(exclude),
            CommaActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using var initial = await ReadAsync(get, cancellationToken);
        AssertCommaProjection(initial.RootElement, member, value);
    }

    [Theory]
    [InlineData(false, "code", "B")]
    [InlineData(true, "office", "Berlin")]
    public async Task PatchRecord_CommaInSchemaIdProjection_ProjectsTheUpdatedRepresentation(
        bool exclude,
        string member,
        string value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreatePeopleRecordAsync(cancellationToken);

        // Act
        using var patch = await PatchPeopleCodeAsync(path + CommaProjectionQuery(exclude), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
        using var updated = await ReadAsync(patch, cancellationToken);
        AssertCommaProjection(updated.RootElement, member, value);
    }

    [Theory]
    [InlineData(false, "code", "B")]
    [InlineData(true, "office", "Berlin")]
    public async Task GetRecords_CommaInSchemaIdProjection_ProjectsEveryResource(
        bool exclude,
        string member,
        string value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreatePeopleRecordAsync(cancellationToken);
        using var patch = await PatchPeopleCodeAsync(path, cancellationToken);

        // Act
        using var list = await SendAsync(
            HttpMethod.Get,
            CommaRecords + CommaProjectionQuery(exclude) + "&startIndex=1",
            CommaActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        using var page = await ReadAsync(list, cancellationToken);
        AssertCommaProjection(
            Assert.Single(
                page
                    .RootElement
                    .GetProperty("Resources")
                    .EnumerateArray()),
            member,
            value);
    }

    [Theory]
    [InlineData(false, "code", "B")]
    [InlineData(true, "office", "Berlin")]
    public async Task PostRecordSearch_CommaInSchemaIdProjection_ProjectsEveryResource(
        bool exclude,
        string member,
        string value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreatePeopleRecordAsync(cancellationToken);
        using var patch = await PatchPeopleCodeAsync(path, cancellationToken);

        // Act
        using var post = await SendAsync(
            HttpMethod.Post,
            CommaRecords + "/.search",
            CommaActor,
            CommaProjectionSearch(exclude),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, post.StatusCode);
        using var postPage = await ReadAsync(post, cancellationToken);
        AssertCommaProjection(
            Assert.Single(
                postPage
                    .RootElement
                    .GetProperty("Resources")
                    .EnumerateArray()),
            member,
            value);
    }

    [Fact]
    public async Task GetRecord_PercentEncodedCommaInSchemaId_SelectsOnlyThatLiteralSchema()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var path = await CreatePeopleRecordAsync(cancellationToken);

        // Act
        using var literal = await SendAsync(
            HttpMethod.Get,
            path + "?attributes=" + Uri.EscapeDataString(EscapedPeopleHr + ":code"),
            CommaActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, literal.StatusCode);
        using var escaped = await ReadAsync(literal, cancellationToken);
        Assert.Equal(
            "independent",
            escaped
                .RootElement
                .GetProperty(EscapedPeopleHr)
                .GetProperty("code")
                .GetString());

        Assert.False(escaped.RootElement.TryGetProperty(PeopleHr, out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostRecordSearch_ProjectionInQueryAndBody_Returns400(
        bool exclude
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreatePeopleRecordAsync(cancellationToken);

        // Act
        using var duplicate = await SendAsync(
            HttpMethod.Post,
            CommaRecords + "/.search" + CommaProjectionQuery(exclude),
            CommaActor,
            CommaProjectionSearch(exclude),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, duplicate.StatusCode);
    }

    private static string[] CommaProjectionFields(
        bool exclude
    ) => exclude
        ? [PeopleHrCode]
        : ["label", PeopleHrCode];

    private static string CommaProjectionOption(
        bool exclude
    ) => exclude
        ? "excludedAttributes"
        : "attributes";

    private static string CommaProjectionQuery(
        bool exclude
    ) => "?"
        + CommaProjectionOption(exclude)
        + "="
        + string.Join(
            ",",
            CommaProjectionFields(exclude)
                .Select(Uri.EscapeDataString));

    private static string CommaProjectionSearch(
        bool exclude
    ) => JsonSerializer.Serialize(
        new Dictionary<string, object>
        {
            ["schemas"] = s_commaSearchSchemas,
            [CommaProjectionOption(exclude)] = CommaProjectionFields(exclude),
            ["startIndex"] = 1,
        });

    private static void AssertCommaProjection(
        JsonElement resource,
        string member,
        string value
    )
    {
        Assert.Equal(
            "Mira",
            resource
                .GetProperty("label")
                .GetString());

        var field = Assert.Single(
            resource
                .GetProperty(PeopleHr)
                .EnumerateObject());

        Assert.Equal((member, value), (field.Name, field.Value.GetString()));
    }

    private async Task<string> CreateJoinedSchemaRecordAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            CommaRecords,
            CommaActor,
            $$$"""
            {"schemas":["urn:example:record","{{{ShortSchema}}}","{{{RightSchema}}}","{{{JoinedSchema}}}"],
             "{{{ShortSchema}}}":{"left":"first"},"{{{RightSchema}}}":{"label":"second"},
             "{{{JoinedSchema}}}":{"label":"joined"}}
            """,
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var receipt = await ReadAsync(created, cancellationToken);

        return CommaRecords
            + "/"
            + receipt
                .RootElement
                .GetProperty("id")
                .GetString()
            + "?attributes=";
    }

    private async Task<string> CreatePeopleRecordAsync(
        CancellationToken cancellationToken
    )
    {
        using var create = await SendAsync(
            HttpMethod.Post,
            CommaRecords,
            CommaActor,
            $$$"""
            {"schemas":["urn:example:record","{{{PeopleHr}}}","{{{EscapedPeopleHr}}}"],"label":"Mira",
             "{{{PeopleHr}}}":{"code":"A","office":"Berlin"},"{{{EscapedPeopleHr}}}":{"code":"independent"}}
            """,
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, create.StatusCode);
        using var receipt = await ReadAsync(create, cancellationToken);

        return CommaRecords
            + "/"
            + receipt
                .RootElement
                .GetProperty("id")
                .GetString();
    }

    private Task<HttpResponseMessage> PatchPeopleCodeAsync(
        string target,
        CancellationToken cancellationToken
    ) => SendAsync(
        HttpMethod.Patch,
        target,
        CommaActor,
        $$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace",
        "path":"{{PeopleHrCode}}","value":"B"}]}
        """,
        cancellationToken);
}
