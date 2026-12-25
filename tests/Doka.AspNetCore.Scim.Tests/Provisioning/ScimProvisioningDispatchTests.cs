using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed class ScimProvisioningDispatchTests : IAsyncLifetime
{
    private const string UserBody = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice","name":{"givenName":"Alice",
        "familyName":"Local"}}
        """;

    private const string ActivePatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","path":"active",
        "value":false}]}
        """;

    private ScimSqliteFile Database
    {
        get => field ?? throw new InvalidOperationException("InitializeAsync creates the database first.");
        set;
    }

    private WebApplication App
    {
        get => field ?? throw new InvalidOperationException("InitializeAsync starts the test host first.");
        set;
    }

    private HttpClient Client
    {
        get => field ?? throw new InvalidOperationException("InitializeAsync starts the test host first.");
        set;
    }

    public async ValueTask InitializeAsync()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        Database = await ScimSqliteFile.CreateAsync(cancellationToken);
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestBudget();
        builder.Services.AddScimTestChallenge();
        builder.Logging.ClearProviders();
        builder
            .WebHost
            .UseKestrel()
            .UseUrls("http://127.0.0.1:0");

        builder.Services.AddSingleton<IScimProvisioningAccessResolver, Access>();
        builder.Services.AddScimTestChannels(ScimResourceCatalog.Standard, "tenant");
        builder.Services.AddDbContext<Host>(options => options
            .UseSqlite(Database.ConnectionString, provider => provider.UseScim())
            .UseScimStore("Guard_"));

        builder.Services.AddSingleton<IScimUserNamePreparation, ScimUserNamePreparation>();
        builder
            .Services
            .AddScimTestTransport()
            .AddScimResourceStore<Host>();

        App = builder.Build();
        App.Use(async (http, next) =>
        {
            http.User = new ClaimsPrincipal(
                new ClaimsIdentity(
                    [
                        new Claim(
                            ClaimTypes.Name,
                            http
                                .Request
                                .Headers["X-Test-Role"]
                                .ToString()),
                    ],
                    "test"));

            await next();
        });

        App
            .MapGroup("/scim")
            .MapScimIdentities();

        await using var scope = App.Services.CreateAsyncScope();
        await scope
            .ServiceProvider
            .GetRequiredService<Host>()
            .Database
            .EnsureCreatedAsync(cancellationToken);

        await App.StartAsync(cancellationToken);
        Client = new HttpClient
        {
            Timeout = Timeout.InfiniteTimeSpan,
            BaseAddress = new Uri(App.Urls.Single() + "/scim/"),
        };
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await App.StopAndDisposeAsync();
        await Database.DisposeAsync();
    }

    [Fact]
    public async Task Get_AfterCreate_ReturnsTheCreatedStrongTag()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var created = await SendAsync(HttpMethod.Post, "Users", UserBody, null, "all", cancellationToken);
        var target = "Users/"
            + Assert
                .IsType<Uri>(created.Headers.Location, exactMatch: false)
                .Segments
                .Last();

        // Act
        using var read = await SendAsync(HttpMethod.Get, target, null, null, "all", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(
            created.Headers.ETag?.Tag,
            Assert.IsType<EntityTagHeaderValue>(read.Headers.ETag, exactMatch: false)
                .Tag);
    }

    [Fact]
    public async Task Patch_TagOfProjectedRead_FailsThePrecondition()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreateUserAsync(cancellationToken);
        using var projected = await SendAsync(
            HttpMethod.Get,
            target + "?attributes=id",
            null,
            null,
            "all",
            cancellationToken);

        // Act
        using var mismatch = await SendAsync(
            HttpMethod.Patch,
            target,
            ActivePatch,
            Assert.IsType<EntityTagHeaderValue>(projected.Headers.ETag, exactMatch: false)
                .Tag,
            "all",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, mismatch.StatusCode);
    }

    // WHY: Patching with the current tag, deleting with the replaced tag and deleting with the new tag is one
    // sequence; the contract is that only the newest strong tag guards a mutation.
    [Fact]
    public async Task PatchThenDelete_CurrentStrongTag_OnlyTheNewestTagGuardsMutation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreateUserAsync(cancellationToken);
        using var read = await SendAsync(HttpMethod.Get, target, null, null, "all", cancellationToken);
        var current = Assert.IsType<EntityTagHeaderValue>(read.Headers.ETag, exactMatch: false)
            .Tag;

        // Act
        using var accepted = await SendAsync(HttpMethod.Patch, target, ActivePatch, current, "all", cancellationToken);
        var changed = Assert.IsType<EntityTagHeaderValue>(accepted.Headers.ETag, exactMatch: false)
            .Tag;

        using var stale = await SendAsync(HttpMethod.Delete, target, null, current, "all", cancellationToken);
        using var check = await SendAsync(HttpMethod.Get, target, null, null, "all", cancellationToken);
        using var body = JsonDocument.Parse(await check.Content.ReadAsByteArrayAsync(cancellationToken));
        using var removed = await SendAsync(HttpMethod.Delete, target, null, changed, "all", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        Assert.NotEqual(current, changed);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.False(
            body
                .RootElement
                .GetProperty("active")
                .GetBoolean());

        Assert.Equal(
            changed,
            body
                .RootElement
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());

        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
    }

    [Fact]
    public async Task Post_NestedFieldOutsideTheGrant_IsForbidden()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var denied = await SendAsync(HttpMethod.Post, "Users", UserBody, null, "limited", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
    }

    [Fact]
    public async Task Put_OmittingAnUngrantedNestedField_KeepsTheField()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreateUserAsync(cancellationToken);

        // Act
        using var replacement = await SendAsync(
            HttpMethod.Put,
            target,
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice"}""",
            null,
            "limited",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, replacement.StatusCode);
        await AssertFamilyNameAsync(target, "Local", cancellationToken);
    }

    [Fact]
    public async Task Patch_SelectorOnUngrantedNestedField_IsForbiddenAndKeepsTheResource()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreateUserAsync(cancellationToken);

        // Act
        using var hiddenFilter = await SendAsync(
            HttpMethod.Patch,
            target,
            """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
            {"op":"remove","path":"emails[type eq \"work\"]"}]}
            """,
            null,
            "limited",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, hiddenFilter.StatusCode);
        await AssertFamilyNameAsync(target, "Local", cancellationToken);
    }

    [Fact]
    public async Task Patch_HostRequiresConditionAndTagIsMissing_ReturnsPreconditionRequired()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreateUserAsync(cancellationToken);

        // Act
        using var missing = await SendAsync(
            HttpMethod.Patch,
            target,
            ActivePatch,
            null,
            "conditional",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionRequired, missing.StatusCode);
    }

    [Fact]
    public async Task Patch_HostPrefersNoContent_ReturnsEmptyResponseWithCommittedTagAndLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var created = await SendAsync(HttpMethod.Post, "Users", UserBody, null, "all", cancellationToken);
        var target = "Users/"
            + Assert
                .IsType<Uri>(created.Headers.Location, exactMatch: false)
                .Segments
                .Last();

        using var read = await SendAsync(HttpMethod.Get, target, null, null, "all", cancellationToken);

        // Act
        using var noContent = await SendAsync(
            HttpMethod.Patch,
            target,
            ActivePatch,
            Assert.IsType<EntityTagHeaderValue>(read.Headers.ETag, exactMatch: false)
                .Tag,
            "conditional",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, noContent.StatusCode);
        Assert.Empty(await noContent.Content.ReadAsByteArrayAsync(cancellationToken));
        Assert.Equal(created.Headers.Location, noContent.Content.Headers.ContentLocation);
        Assert.NotNull(noContent.Headers.ETag);
        using var committed = await SendAsync(HttpMethod.Get, target, null, null, "conditional", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, committed.StatusCode);
        Assert.Equal(committed.Headers.ETag, noContent.Headers.ETag);
    }

    [Fact]
    public async Task Patch_HostPrefersNoContentButAttributesAreSelected_ReturnsTheSelectedProjection()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreateUserAsync(cancellationToken);
        using var selectedRead = await SendAsync(
            HttpMethod.Get,
            target + "?attributes=id",
            null,
            null,
            "conditional",
            cancellationToken);

        // Act
        using var selected = await SendAsync(
            HttpMethod.Patch,
            target + "?attributes=id",
            ActivePatch,
            Assert.IsType<EntityTagHeaderValue>(selectedRead.Headers.ETag, exactMatch: false)
                .Tag,
            "conditional",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, selected.StatusCode);
        using var body = JsonDocument.Parse(await selected.Content.ReadAsByteArrayAsync(cancellationToken));
        Assert.True(body.RootElement.TryGetProperty("id", out _));
        Assert.False(body.RootElement.TryGetProperty("userName", out _));
        Assert.False(body.RootElement.TryGetProperty("active", out _));
    }

    [Fact]
    public async Task Get_RoleWithoutMembershipAccess_HidesMembersUnderAnotherTag()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (createdTag, target, _) = await CreateGroupWithMemberAsync(cancellationToken);

        // Act
        using var hidden = await SendAsync(HttpMethod.Get, target, null, null, "hide-members", cancellationToken);

        // Assert
        using var get = JsonDocument.Parse(await hidden.Content.ReadAsByteArrayAsync(cancellationToken));
        Assert.False(get.RootElement.TryGetProperty("members", out _));
        Assert.NotEqual(createdTag, hidden.Headers.ETag);
    }

    // WHY: Reading the hidden variant and patching another field with its tag is one sequence; the contract is that
    // restricted memberships stay hidden from the response and survive the edit unchanged.
    [Fact]
    public async Task Patch_TagOfHiddenMembershipVariant_EditsOtherFieldsAndPreservesHiddenMembers()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, target, member) = await CreateGroupWithMemberAsync(cancellationToken);

        // Act
        using var hidden = await SendAsync(HttpMethod.Get, target, null, null, "hide-members", cancellationToken);
        using var edited = await SendAsync(
            HttpMethod.Patch,
            target,
            """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace",
            "path":"displayName","value":"Edited"}]}
            """,
            Assert.IsType<EntityTagHeaderValue>(hidden.Headers.ETag, exactMatch: false)
                .Tag,
            "hide-members",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        using var editedBody = JsonDocument.Parse(await edited.Content.ReadAsByteArrayAsync(cancellationToken));
        Assert.False(editedBody.RootElement.TryGetProperty("members", out _));
        using var unrestricted = await SendAsync(HttpMethod.Get, target, null, null, "all", cancellationToken);
        using var after = JsonDocument.Parse(await unrestricted.Content.ReadAsByteArrayAsync(cancellationToken));
        Assert.Equal(
            member.AbsoluteUri,
            after
                .RootElement
                .GetProperty("members")[0]
                .GetProperty("$ref")
                .GetString());
    }

    private async Task<string> CreateUserAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(HttpMethod.Post, "Users", UserBody, null, "all", cancellationToken);

        return "Users/"
            + Assert
                .IsType<Uri>(created.Headers.Location, exactMatch: false)
                .Segments
                .Last();
    }

    private async Task<(EntityTagHeaderValue? CreatedTag, string Target, Uri Member)> CreateGroupWithMemberAsync(
        CancellationToken cancellationToken
    )
    {
        using var user = await SendAsync(HttpMethod.Post, "Users", UserBody, null, "all", cancellationToken);
        var member = Assert.IsType<Uri>(user.Headers.Location, exactMatch: false);
        var groupBody = new JsonObject
        {
            ["schemas"] = new JsonArray(ScimIdentitySchemas.Group.Id),
            ["displayName"] = "Example",
            ["members"] = new JsonArray(new JsonObject { ["$ref"] = member.AbsoluteUri }),
        };

        using var created = await SendAsync(
            HttpMethod.Post,
            "Groups",
            groupBody.ToJsonString(),
            null,
            "all",
            cancellationToken);

        return (created.Headers.ETag, "Groups/"
            + Assert
                .IsType<Uri>(created.Headers.Location, exactMatch: false)
                .Segments
                .Last(), member);
    }

    private async Task AssertFamilyNameAsync(
        string target,
        string expected,
        CancellationToken cancellationToken
    )
    {
        using var read = await SendAsync(HttpMethod.Get, target, null, null, "all", cancellationToken);
        using var body = JsonDocument.Parse(await read.Content.ReadAsByteArrayAsync(cancellationToken));
        Assert.Equal(
            expected,
            body
                .RootElement
                .GetProperty("name")
                .GetProperty("familyName")
                .GetString());
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string target,
        string? body,
        string? tag,
        string role,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(method, new Uri(target, UriKind.Relative));
        request.Headers.Add("X-Test-Role", role);
        if (tag is not null)
        {
            request.Headers.IfMatch.Add(
                tag == "*"
                    ? EntityTagHeaderValue.Any
                    : EntityTagHeaderValue.Parse(tag));
        }

        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/scim+json");
        }

        return await Client.SendAsync(request, cancellationToken);
    }

    private sealed class Host : DbContext
    {
        public Host(
            DbContextOptions<Host> options
        ) : base(options) { }
    }

    private sealed class Access : IScimProvisioningAccessResolver
    {
        private static readonly Uri s_serviceBase = new("https://example.test/scim");

        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        )
        {
            var role = caller.Identity?.Name;

            return ValueTask.FromResult<ScimProvisioningAccess?>(
                new ScimProvisioningAccess(
                    new ScimProvisioningScope(
                        "tenant",
                        "source",
                        Assert.IsType<string>(role, exactMatch: false),
                        relatedIds: role == "hide-members"
                            ? []
                            : null),
                    s_serviceBase,
                    _ => true,
                    (_, field) => role != "limited" || field != "emails.type",
                    (_, field) => role != "limited" || field != "name.familyName")
                {
                    RequireIfMatch = role == "conditional",
                    PreferNoContentForPatch = role == "conditional",
                });
        }
    }
}
