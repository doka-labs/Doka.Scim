namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string PrimaryRoot = "/lifecycle/";

    private static readonly string[] s_primaryAttributes =
    [
        "addresses",
        "emails",
        "phoneNumbers",
        "ims",
        "photos",
        "entitlements",
        "roles",
        "x509Certificates",
    ];

    private static readonly string[] s_duplicatePrimaryWrites = ["POST", "PUT", "PATCH add", "PATCH replace"];

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string> PrimaryAttributes => new(s_primaryAttributes);

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string, string> DuplicatePrimaryWrites => new(
        s_primaryAttributes.SelectMany(attribute => s_duplicatePrimaryWrites.Select(write => (attribute, write))));

    [Theory]
    [MemberData(nameof(PrimaryAttributes))]
    public async Task GetUserSchema_PrimarySubAttribute_IsAnOptionalReadWriteSingleBoolean(
        string attribute
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var discovery = await SendAsync(
            HttpMethod.Get,
            "/features/Schemas/" + ScimIdentitySchemas.User.Id,
            "source-a",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, discovery.StatusCode);
        using var schema = await ReadAsync(discovery, cancellationToken);
        var descriptor = FindSchemaAttribute(schema.RootElement, attribute);
        var primary = Assert.Single(
            descriptor
                .GetProperty("subAttributes")
                .EnumerateArray(),
            entry => entry
                .GetProperty("name")
                .ValueEquals("primary"));

        Assert.Equal(
            "boolean",
            primary
                .GetProperty("type")
                .GetString());

        Assert.False(
            primary
                .GetProperty("multiValued")
                .GetBoolean());

        Assert.False(
            primary
                .GetProperty("required")
                .GetBoolean());

        Assert.Equal(
            "readWrite",
            primary
                .GetProperty("mutability")
                .GetString());

        Assert.Equal(
            "default",
            primary
                .GetProperty("returned")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(PrimaryAttributes))]
    public async Task PostUser_OnePrimaryValue_ReturnsThatValuePreferred(
        string attribute
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UsePrimaryRoot();

        // Act
        using var created = await PostPrimaryUserAsync(attribute, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var user = await ReadAsync(created, cancellationToken);
        AssertPreferred(user, attribute, "work", "home", false);
    }

    [Theory]
    [MemberData(nameof(PrimaryAttributes))]
    public async Task PatchUser_PrimaryMovedToTheOtherValue_RenewsTheVersion(
        string attribute
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UsePrimaryRoot();
        using var created = await PostPrimaryUserAsync(attribute, cancellationToken);
        var path = await PrimaryUserPathAsync(created, cancellationToken);

        // Act
        using var changed = await MovePrimaryHomeAsync(attribute, path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.NotNull(changed.Headers.ETag);
        Assert.NotEqual(created.Headers.ETag, changed.Headers.ETag);
    }

    [Theory]
    [MemberData(nameof(DuplicatePrimaryWrites))]
    public async Task WriteUser_TwoPrimaryValues_Returns400InvalidValue(
        string attribute,
        string write
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UsePrimaryRoot();
        using var created = await PostPrimaryUserAsync(attribute, cancellationToken);
        var path = await PrimaryUserPathAsync(created, cancellationToken);
        var (method, target, body) = DuplicatePrimaryWrite(attribute, write, path);

        // Act
        using var refused = await SendAsync(method, target, "cache", body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        using var error = await ReadAsync(refused, cancellationToken);
        Assert.Equal(
            "invalidValue",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(PrimaryAttributes))]
    public async Task PostBulk_UserWithTwoPrimaryValues_RejectsTheOperationWithInvalidValue(
        string attribute
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UsePrimaryRoot();

        // Act
        using var bulk = await PostDuplicatePrimaryBulkAsync(attribute, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, bulk.StatusCode);
        using var result = await ReadAsync(bulk, cancellationToken);
        var rejected = Assert.Single(
            result
                .RootElement
                .GetProperty("Operations")
                .EnumerateArray());

        Assert.Equal(
            "400",
            rejected
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "invalidValue",
            rejected
                .GetProperty("response")
                .GetProperty("scimType")
                .GetString());
    }

    // WHY: Rollback contract: after the primary moved, every refused write with two primary values, direct or in
    // bulk, must leave the moved primary, the version and the create-then-patch journal untouched.
    [Theory]
    [MemberData(nameof(PrimaryAttributes))]
    public async Task WriteUser_TwoPrimaryValuesAfterAMove_KeepsTheMovedPrimaryVersionAndJournal(
        string attribute
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        UsePrimaryRoot();
        using var created = await PostPrimaryUserAsync(attribute, cancellationToken);
        var path = await PrimaryUserPathAsync(created, cancellationToken);
        using var changed = await MovePrimaryHomeAsync(attribute, path, cancellationToken);

        // Act
        foreach (var write in s_duplicatePrimaryWrites)
        {
            var (method, target, body) = DuplicatePrimaryWrite(attribute, write, path);
            using var refused = await SendAsync(method, target, "cache", body, cancellationToken);
        }

        using var bulk = await PostDuplicatePrimaryBulkAsync(attribute, cancellationToken);

        // Assert
        using var loaded = await SendAsync(HttpMethod.Get, path, "cache", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, loaded.StatusCode);
        using var current = await ReadAsync(loaded, cancellationToken);
        AssertPreferred(current, attribute, "home", "work", true);
        Assert.Equal(changed.Headers.ETag, loaded.Headers.ETag);
        await using var lifetime = App.Services.CreateAsyncScope();
        var revisions = await lifetime
            .ServiceProvider
            .GetRequiredService<HostContext>()
            .Set<ScimJournalEntry>()
            .OrderBy(row => row.Revision)
            .Select(row => row.Operation)
            .ToArrayAsync(cancellationToken);

        Assert.Equal(["create", "patch"], revisions);
    }

    private void UsePrimaryRoot() => App.Services.GetRequiredService<Access>()
        .ServiceBase = new Uri(Assert.IsType<Uri>(Client.BaseAddress, exactMatch: false), PrimaryRoot);

    private Task<HttpResponseMessage> PostPrimaryUserAsync(
        string attribute,
        CancellationToken cancellationToken
    ) => SendAsync(
        HttpMethod.Post,
        PrimaryRoot + "Users",
        "cache",
        $$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"postal",
         "{{attribute}}":[{"type":"work","primary":true},{"type":"home"}]}
        """,
        cancellationToken);

    private static async Task<string> PrimaryUserPathAsync(
        HttpResponseMessage created,
        CancellationToken cancellationToken
    )
    {
        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var user = await ReadAsync(created, cancellationToken);

        return PrimaryRoot
            + "Users/"
            + user
                .RootElement
                .GetProperty("id")
                .GetString();
    }

    private Task<HttpResponseMessage> MovePrimaryHomeAsync(
        string attribute,
        string path,
        CancellationToken cancellationToken
    ) => SendAsync(
        HttpMethod.Patch,
        path,
        "cache",
        $$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
         "Operations":[{"op":"replace","path":"{{attribute}}[type eq \"home\"].primary","value":true}]}
        """,
        cancellationToken);

    private static string DuplicatePrimaryUser(
        string attribute
    ) => $$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"duplicate",
         "{{attribute}}":[{"type":"work","primary":true},{"type":"home","primary":true}]}
        """;

    private static (HttpMethod Method, string Target, string Body) DuplicatePrimaryWrite(
        string attribute,
        string write,
        string path
    ) => write switch
    {
        "POST" => (HttpMethod.Post, PrimaryRoot + "Users", DuplicatePrimaryUser(attribute)),
        "PUT" => (HttpMethod.Put, path, DuplicatePrimaryUser(attribute)),
        _ => (HttpMethod.Patch, path, $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
             "Operations":[{"op":"{{write["PATCH ".Length..]}}","path":"{{attribute}}","value":[{"type":"one",
             "primary":true},{"type":"two","primary":true}]}]}
            """),
    };

    private Task<HttpResponseMessage> PostDuplicatePrimaryBulkAsync(
        string attribute,
        CancellationToken cancellationToken
    ) => SendAsync(
        HttpMethod.Post,
        PrimaryRoot + "Bulk",
        "cache",
        $$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],
         "Operations":[{"method":"POST","path":"/Users","bulkId":"duplicate",
         "data":{{DuplicatePrimaryUser(attribute)}} }]}
        """,
        cancellationToken);

    private static void AssertPreferred(
        JsonDocument document,
        string attribute,
        string preferred,
        string other,
        bool requireExplicitFalse
    )
    {
        var values = document
            .RootElement
            .GetProperty(attribute)
            .EnumerateArray()
            .ToDictionary(item => Assert.IsType<string>(
                item
                    .GetProperty("type")
                    .GetString(),
                exactMatch: false));

        Assert.Equal(2, values.Count);
        Assert.True(
            values[preferred]
                .GetProperty("primary")
                .GetBoolean());

        var present = values[other]
            .TryGetProperty("primary", out var flag);

        Assert.True(present || !requireExplicitFalse);
        Assert.False(present && flag.GetBoolean());
    }
}
