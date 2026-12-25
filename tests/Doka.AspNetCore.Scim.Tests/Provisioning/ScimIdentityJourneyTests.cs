using System.Runtime.CompilerServices;
using Doka.AspNetCore.Scim.Credentials;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Credentials;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests : IAsyncLifetime
{
    private const string PrivateAlice = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice","displayName":"Private"}
        """;

    private const string CertifiedAlice = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice",
        "x509Certificates":[{"value":"AQID"}]}
        """;

    private const string OriginalAlice = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice","displayName":"Original",
        "active":true}
        """;

    private const string InactiveAlice = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice","active":false}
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
        builder
            .WebHost
            .UseKestrel()
            .UseUrls("http://127.0.0.1:0");

        AddJourneyServices(builder.Services);
        App = builder.Build();
        App.UseAuthentication();
        App.Use(async (http, next) =>
        {
            if (http.Request.Headers.ContainsKey("X-Test-Host-NoStore"))
            {
                http.Response.Headers.CacheControl = "no-store";
            }

            await next();
        });

        MapJourneyEndpoints(App);
        await using var scope = App.Services.CreateAsyncScope();
        await scope
            .ServiceProvider
            .GetRequiredService<HostContext>()
            .Database
            .EnsureCreatedAsync(cancellationToken);

        await App.StartAsync(cancellationToken);
        Client = new HttpClient
        {
            Timeout = Timeout.InfiniteTimeSpan,
            BaseAddress = new Uri(App.Urls.Single() + "/scim/v2/"),
        };
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await App.StopAndDisposeAsync();
        await Database.DisposeAsync();
    }

    [Fact]
    public async Task Post_NewUser_ReturnsCreatedWithItsLocationAndSubmittedActiveState()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            "source-a",
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"Alice","active":false,
            "displayName":"Alice Example"}
            """,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var user = await ReadAsync(created, cancellationToken);
        var id = Assert.IsType<string>(
            user
                .RootElement
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        Assert.EndsWith(
            "/Users/" + id,
            Assert.IsType<Uri>(created.Headers.Location, exactMatch: false)
                .AbsoluteUri,
            StringComparison.Ordinal);

        Assert.False(
            user
                .RootElement
                .GetProperty("active")
                .GetBoolean());
    }

    [Fact]
    public async Task Get_RequestedAttributes_ReturnsOnlyTheRequestedStoredFields()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await CreateAliceAsync(cancellationToken);

        // Act
        using var stored = await SendAsync(
            HttpMethod.Get,
            "Users/" + id + "?attributes=id,userName",
            "source-a",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, stored.StatusCode);
        using var read = await ReadAsync(stored, cancellationToken);
        Assert.Equal(
            "Alice",
            read
                .RootElement
                .GetProperty("userName")
                .GetString());

        Assert.False(read.RootElement.TryGetProperty("displayName", out _));
    }

    [Theory]
    [InlineData("?source=source-a", "source-b")]
    [InlineData("", "tenant-b")]
    public async Task Get_CallerFromAnotherInventory_Returns404(
        string query,
        string principal
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await CreateAliceAsync(cancellationToken);

        // Act
        using var hidden = await SendAsync(HttpMethod.Get, "Users/" + id + query, principal, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
    }

    [Fact]
    public async Task Get_RequestedFieldWithoutReadGrant_ReturnsTheIdWithoutTheField()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await CreateAliceAsync(cancellationToken);

        // Act
        using var restricted = await SendAsync(
            HttpMethod.Get,
            "Users/" + id + "?attributes=displayName",
            "restricted",
            cancellationToken);

        // Assert
        using var fields = await ReadAsync(restricted, cancellationToken);
        Assert.True(fields.RootElement.TryGetProperty("id", out _));
        Assert.False(fields.RootElement.TryGetProperty("displayName", out _));
    }

    [Fact]
    public async Task Post_FieldWithoutWriteGrant_Returns403AndCommitsNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var denied = await SendAsync(HttpMethod.Post, "Users", "restricted", CertifiedAlice, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        await using var scope = App.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<HostContext>();
        Assert.Equal(
            0,
            await context
                .Set<ScimUser>()
                .CountAsync(cancellationToken));
    }

    [Fact]
    public async Task Post_HiddenField_CreatesTheUserWithoutIt()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var created = await SendAsync(HttpMethod.Post, "Users", "restricted", PrivateAlice, cancellationToken);

        using var receipt = await ReadAsync(created, cancellationToken);
        using var stored = await SendAsync(
            HttpMethod.Get,
            "Users/"
            + receipt
                .RootElement
                .GetProperty("id")
                .GetString(),
            "source-a",
            cancellationToken);

        using var representation = await ReadAsync(stored, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.False(representation.RootElement.TryGetProperty("displayName", out _));
    }

    [Fact]
    public async Task Post_UserNameDifferingOnlyInCase_Returns409AndKeepsTheOneCommittedUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var success = await SendAsync(HttpMethod.Post, "Users", "source-a", PrivateAlice, cancellationToken);
        success.EnsureSuccessStatusCode();
        using var created = await ReadAsync(success, cancellationToken);
        var id = created
            .RootElement
            .GetProperty("id")
            .GetString();

        // Act
        using var duplicate = await SendAsync(
            HttpMethod.Post,
            "Users",
            "source-a",
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"ALICE","displayName":"Changed"}
            """,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, success.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        using var failure = await ReadAsync(duplicate, cancellationToken);
        Assert.Equal(
            "uniqueness",
            failure
                .RootElement
                .GetProperty("scimType")
                .GetString());

        using var stored = await SendAsync(HttpMethod.Get, "Users/" + id, "source-a", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, stored.StatusCode);
        using var read = await ReadAsync(stored, cancellationToken);
        Assert.Equal(
            "Private",
            read
                .RootElement
                .GetProperty("displayName")
                .GetString());

        Assert.Equal(
            created
                .RootElement
                .GetProperty("meta")
                .GetProperty("version")
                .GetString(),
            read
                .RootElement
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());

        await using var scope = App.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<HostContext>();
        Assert.Equal(
            1,
            await context
                .Set<ScimUser>()
                .CountAsync(cancellationToken));

        Assert.Equal(
            1,
            await context
                .Set<ScimJournalEntry>()
                .CountAsync(cancellationToken));
    }

    [Fact]
    public async Task Post_ClientSuppliedIdAndMeta_AssignsTheServerIdentityLocationAndVersion()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            "source-a",
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice","id":"client-id",
             "meta":{"location":"https://example.invalid/client-id","resourceType":"Group","version":"client-version",
             "VERSION":"repeated"}}
            """,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var representation = await ReadAsync(created, cancellationToken);
        var id = Assert.IsType<string>(
            representation
                .RootElement
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        Assert.NotEqual("client-id", id);
        var location = Assert.IsType<Uri>(created.Headers.Location);
        Assert.EndsWith("/Users/" + id, location.AbsoluteUri, StringComparison.Ordinal);
        using var stored = await SendAsync(HttpMethod.Get, "Users/" + id, "source-a", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, stored.StatusCode);
        using var read = await ReadAsync(stored, cancellationToken);
        var version = Assert
            .IsType<EntityTagHeaderValue>(stored.Headers.ETag)
            .ToString();

        Assert.NotEqual("client-version", version);
        AssertServerMeta(representation, location, version);
        AssertServerMeta(read, location, version);
        using var unknown = await SendAsync(HttpMethod.Get, "Users/client-id", "source-a", cancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task Post_Group_ReturnsJsonGroupWithoutUserFields()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Groups",
            "source-a",
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"Management"}
            """,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(
            "application/json",
            Assert
                .IsType<MediaTypeHeaderValue>(response.Content.Headers.ContentType, exactMatch: false)
                .ToString());

        using var group = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            "Group",
            group
                .RootElement
                .GetProperty("meta")
                .GetProperty("resourceType")
                .GetString());

        Assert.False(group.RootElement.TryGetProperty("userName", out _));
    }

    [Fact]
    public async Task Put_ReplacementOmittingAHiddenField_KeepsItAndSucceeds()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await CreateIdAsync("Users", "source-a", OriginalAlice, cancellationToken);

        // Act
        using var replaced = await SendAsync(
            HttpMethod.Put,
            "Users/" + id,
            "restricted",
            InactiveAlice,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);
    }

    // WHY: Put, read, patch and delete run in this order against one created resource; the contract is that every
    // step addresses the creation location and that each write issues a new version.
    [Fact]
    public async Task PutPatchDelete_OneCreatedUser_UseTheCreationLocationWithFreshVersions()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var created = await SendAsync(HttpMethod.Post, "Users", "source-a", OriginalAlice, cancellationToken);
        created.EnsureSuccessStatusCode();
        using var first = await ReadAsync(created, cancellationToken);
        var path = "Users/"
            + first
                .RootElement
                .GetProperty("id")
                .GetString();

        // Act
        using var updated = await SendAsync(HttpMethod.Put, path, "source-a", InactiveAlice, cancellationToken);
        using var next = await ReadAsync(updated, cancellationToken);
        using var afterPut = await SendAsync(HttpMethod.Get, path, "source-a", cancellationToken);
        using var afterPutBody = await ReadAsync(afterPut, cancellationToken);
        using var patched = await SendAsync(
            HttpMethod.Patch,
            path,
            "source-a",
            """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","path":"active",
            "value":true}]}
            """,
            cancellationToken);

        using var final = await ReadAsync(patched, cancellationToken);
        using var removed = await SendAsync(HttpMethod.Delete, path, "source-a", cancellationToken);
        using var missing = await SendAsync(HttpMethod.Get, path, "source-a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.False(next.RootElement.TryGetProperty("displayName", out _));
        Assert.False(
            next
                .RootElement
                .GetProperty("active")
                .GetBoolean());

        Assert.Equal(afterPut.Headers.ETag, updated.Headers.ETag);
        Assert.Equal(HttpStatusCode.OK, afterPut.StatusCode);
        Assert.Equal(
            Assert
                .IsType<EntityTagHeaderValue>(afterPut.Headers.ETag)
                .ToString(),
            next
                .RootElement
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());

        Assert.Equal(
            updated.Content.Headers.ContentLocation?.AbsoluteUri,
            next
                .RootElement
                .GetProperty("meta")
                .GetProperty("location")
                .GetString());

        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        Assert.True(
            final
                .RootElement
                .GetProperty("active")
                .GetBoolean());

        var location = Assert.IsType<Uri>(created.Headers.Location);
        AssertLocatedVersion(created, first, location);
        AssertLocatedVersion(afterPut, afterPutBody, location);
        AssertLocatedVersion(patched, final, location);
        Assert.NotEqual(created.Headers.ETag, afterPut.Headers.ETag);
        Assert.NotEqual(afterPut.Headers.ETag, patched.Headers.ETag);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Get_ExcludedAttributes_KeepsTheIdLocationAndVersion()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var created = await SendAsync(HttpMethod.Post, "Users", "source-a", OriginalAlice, cancellationToken);
        created.EnsureSuccessStatusCode();
        using var first = await ReadAsync(created, cancellationToken);
        var id = Assert.IsType<string>(
            first
                .RootElement
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        // Act
        using var projected = await SendAsync(
            HttpMethod.Get,
            "Users/" + id + "?excludedAttributes=id,active",
            "source-a",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, projected.StatusCode);
        using var subset = await ReadAsync(projected, cancellationToken);
        Assert.Equal(
            id,
            subset
                .RootElement
                .GetProperty("id")
                .GetString());

        Assert.False(subset.RootElement.TryGetProperty("active", out _));
        Assert.Equal(created.Headers.Location, projected.Content.Headers.ContentLocation);
        Assert.Equal(
            Assert
                .IsType<EntityTagHeaderValue>(projected.Headers.ETag)
                .ToString(),
            subset
                .RootElement
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());
    }

    [Fact]
    public async Task Get_MeInTheBoundInventory_ReturnsThePermanentLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var location = await BindSubjectAsync("alice", cancellationToken);

        // Act
        using var read = await SendAsync(HttpMethod.Get, "Me", "source-a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(location, read.Headers.Location);
    }

    [Fact]
    public async Task Get_MeFromAnotherInventory_Returns404WithoutLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await BindSubjectAsync("alice", cancellationToken);

        // Act
        using var missing = await SendAsync(HttpMethod.Get, "Me", "source-b", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Null(missing.Headers.Location);
    }

    [Fact]
    public async Task Get_MeWithStaleIfMatch_Returns412ErrorWithOnlyThePermanentLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var location = await BindSubjectAsync("conditional-subject", cancellationToken);

        // Act
        using var response = await SendConditionalAsync(
            HttpMethod.Get,
            "Me",
            "source-a",
            null,
            new EntityTagHeaderValue("\"stale\""),
            null,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal(location, response.Headers.Location);
        Assert.Null(response.Content.Headers.ContentLocation);
        using var error = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            "412",
            error
                .RootElement
                .GetProperty("status")
                .GetString());
    }

    [Fact]
    public async Task Head_MeWithStaleIfMatch_Returns412WithOnlyThePermanentLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var location = await BindSubjectAsync("conditional-subject", cancellationToken);

        // Act
        using var response = await SendConditionalAsync(
            HttpMethod.Head,
            "Me",
            "source-a",
            null,
            new EntityTagHeaderValue("\"stale\""),
            null,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal(location, response.Headers.Location);
        Assert.Null(response.Content.Headers.ContentLocation);
    }

    [Fact]
    public async Task Get_MeWithStaleIfMatch_ResolvesTheSubjectAsOftenAsASuccessfulRead()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var location = await BindSubjectAsync("conditional-subject", cancellationToken);
        var binding = App.Services.GetRequiredService<SubjectBinding>();
        var resolutions = new StrongBox<int>();
        binding.AfterResolve = () => Interlocked.Increment(ref resolutions.Value);
        using var success = await SendAsync(HttpMethod.Get, "Me", "source-a", cancellationToken);
        RequireOutcome(HttpStatusCode.OK, success.StatusCode);
        var successfulResolutions = Volatile.Read(ref resolutions.Value);

        // Act
        using var response = await SendConditionalAsync(
            HttpMethod.Get,
            "Me",
            "source-a",
            null,
            new EntityTagHeaderValue("\"stale\""),
            null,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, response.StatusCode);
        Assert.Equal(location, response.Headers.Location);
        Assert.Equal(successfulResolutions, Volatile.Read(ref resolutions.Value) - successfulResolutions);
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    public async Task Read_MeWithStaleIfMatchFromAnotherInventory_Returns404WithoutLocation(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await BindSubjectAsync("conditional-subject", cancellationToken);

        // Act
        using var denied = await SendConditionalAsync(
            new HttpMethod(method),
            "Me",
            "source-b",
            null,
            new EntityTagHeaderValue("\"stale\""),
            null,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        Assert.Null(denied.Headers.Location);
    }

    [Fact]
    public async Task Delete_BoundMe_Returns204WithThePermanentLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var location = await BindSubjectAsync("deleted-subject", cancellationToken);

        // Act
        using var deleted = await SendAsync(HttpMethod.Delete, "Me", "source-a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(location, deleted.Headers.Location);
    }

    [Theory]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task Write_MeAfterTheBoundUserWasDeleted_Returns404WithoutTheFormerLocation(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        const string user =
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"deleted-subject"}""";

        const string patch = """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
            + """{"op":"replace","path":"active","value":false}]}""";

        await BindSubjectAsync("deleted-subject", cancellationToken);
        using var deleted = await SendAsync(HttpMethod.Delete, "Me", "source-a", cancellationToken);
        deleted.EnsureSuccessStatusCode();

        // Act
        using var stale = await SendAsync(
            new HttpMethod(method),
            "Me",
            "source-a",
            method switch
            {
                "PUT" => user, "PATCH" => patch, _ => null,
            },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, stale.StatusCode);
        Assert.Null(stale.Headers.Location);
        Assert.Null(stale.Content.Headers.ContentLocation);
    }

    [Theory]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    public async Task Write_MalformedBodyToTheBoundMe_Returns400WithThePermanentLocation(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var location = await BindSubjectAsync("subject-input-error", cancellationToken);

        // Act
        using var live = await SendAsync(new HttpMethod(method), "Me", "source-a", "{", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, live.StatusCode);
        Assert.Equal(location, live.Headers.Location);
    }

    [Theory]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    public async Task Write_MalformedBodyAfterTheBoundUserWasDeleted_Returns400WithoutLocation(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await BindSubjectAsync("subject-input-error", cancellationToken);
        using var removed = await SendAsync(HttpMethod.Delete, "Me", "source-a", cancellationToken);
        removed.EnsureSuccessStatusCode();

        // Act
        using var stale = await SendAsync(new HttpMethod(method), "Me", "source-a", "{", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, stale.StatusCode);
        Assert.Null(stale.Headers.Location);
        Assert.Null(stale.Content.Headers.ContentLocation);
    }

    [Fact]
    public async Task Get_MeReboundDuringResolution_Returns404WithoutTheFormerTargetOrLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await BindSubjectAsync("former-subject", cancellationToken);
        var binding = App.Services.GetRequiredService<SubjectBinding>();
        binding.AfterResolve = () => binding.Id = "new-target";

        // Act
        using var response = await SendAsync(HttpMethod.Get, "Me", "source-a", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.Null(response.Content.Headers.ContentLocation);
        Assert.Null(response.Headers.ETag);
        Assert.DoesNotContain(
            "former-subject",
            await response.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    private Task<string> CreateAliceAsync(
        CancellationToken cancellationToken
    ) => CreateIdAsync(
        "Users",
        "source-a",
        """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"Alice","active":false,
        "displayName":"Alice Example"}
        """,
        cancellationToken);

    private async Task<string> CreateIdAsync(
        string collection,
        string principal,
        string body,
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(HttpMethod.Post, collection, principal, body, cancellationToken);
        created.EnsureSuccessStatusCode();
        using var document = await ReadAsync(created, cancellationToken);

        return Assert.IsType<string>(
            document
                .RootElement
                .GetProperty("id")
                .GetString(),
            exactMatch: false);
    }

    private async Task<Uri> BindSubjectAsync(
        string userName,
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            "source-a",
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":""" + "\"" + userName + "\"}",
            cancellationToken);

        created.EnsureSuccessStatusCode();
        using var document = await ReadAsync(created, cancellationToken);
        App.Services.GetRequiredService<SubjectBinding>()
            .Id = document
            .RootElement
            .GetProperty("id")
            .GetString();

        return Assert.IsType<Uri>(created.Headers.Location, exactMatch: false);
    }

    private static void AssertServerMeta(
        JsonDocument document,
        Uri location,
        string version
    )
    {
        var meta = document.RootElement.GetProperty("meta");
        Assert.Equal(
            "User",
            meta
                .GetProperty("resourceType")
                .GetString());

        Assert.Equal(
            location.AbsoluteUri,
            meta
                .GetProperty("location")
                .GetString());

        Assert.Equal(
            version,
            meta
                .GetProperty("version")
                .GetString());
    }

    private static void AssertLocatedVersion(
        HttpResponseMessage response,
        JsonDocument body,
        Uri location
    )
    {
        Assert.Equal(location, response.Content.Headers.ContentLocation);
        var meta = body.RootElement.GetProperty("meta");
        Assert.Equal(
            location.AbsoluteUri,
            meta
                .GetProperty("location")
                .GetString());

        var tag = Assert.IsType<EntityTagHeaderValue>(response.Headers.ETag);
        Assert.Equal(
            tag.ToString(),
            meta
                .GetProperty("version")
                .GetString());
    }

    private void AddJourneyServices(
        IServiceCollection services
    )
    {
        services
            .AddAuthentication("test")
            .AddScheme<AuthenticationSchemeOptions, JourneyAuthentication>("test", _ => { });

        services.AddHttpContextAccessor();
        services.AddSingleton<Access>();
        services.AddScoped(_ => new ScimOperationBudgetOptions { Write = s_releaseBudget });

        // WHY: Membership journeys issue a burst of authorized searches whose results must be independent of host
        // speed.
        services.AddSingleton(
            new ScimSearchRateOptions
            {
                Client = new ScimSearchRateBudget(32, 5, TimeSpan.FromSeconds(1)),
            });

        services.AddSingleton<IScimEntraProfileAuthority, ScimEntraLab.Authority>();
        services.AddSingleton<IScimProvisioningAccessResolver>(provider => provider.GetRequiredService<Access>());
        services.AddSingleton<IScimAccessAudit>(_audit);
        services.AddSingleton<IScimDiscoveryAccessResolver, CatalogGrant>();
        var http = new HttpContextAccessor();
        services.AddScimTestProfileChannels(
            [
                ScimResourceCatalog.Standard,
                new ScimResourceCatalog([s_asset]),
                new ScimResourceCatalog([s_capitalBadge, s_lowerBadge]),
                new ScimResourceCatalog([s_personRecord]),
                new ScimResourceCatalog([s_employeeKeyUser]),
                new ScimResourceCatalog([s_binaryAsset, s_binaryUser]),
                new ScimResourceCatalog([s_employee, s_site]),
                new ScimResourceCatalog([s_escaped, s_percentZero]),
                new ScimResourceCatalog([s_contactUser]),
                new ScimResourceCatalog([s_privateType]),
            ],
            caller => JourneyTenant(caller, http.HttpContext),
            caller => Access.ProfileOf(caller, http.HttpContext),
            "a",
            "b",
            "north",
            "south");

        services.AddSingleton<SubjectBinding>();
        services.AddSingleton<IScimMeResolver>(provider => provider.GetRequiredService<SubjectBinding>());
        services.AddDbContext<HostContext>(ConfigureHostContext);
        services.AddSingleton<IScimUserNamePreparation, ScimUserNamePreparation>();
        services.AddSingleton<CacheCredentialReader>();
        services.AddSingleton<IScimProtectedPatchSelectorAuthority, PrivateListComparisonGrant>();
        services.AddSingleton<IScimCustomAttributeProtection>(
            new ScimCustomAttributeProtection(new ScimReplaceableKeyRing()));

        services.AddSingleton(provider
            => CreateCacheTestCredentials(provider.GetRequiredService<CacheCredentialReader>()));

        if (_generateEmployeeKey)
        {
            services.AddSingleton<IScimReadOnlyAttributeGenerator<HostContext>, EmployeeKeyGenerator>();
        }

        if (_generatePrivateEmployeeFields)
        {
            services.AddSingleton<IScimReadOnlyAttributeGenerator<HostContext>, PrivateEmployeeGenerator>();
            services.AddSingleton<ScimJournalPolicy, EmployeeFieldJournalPolicy>();
        }

        services.AddSingleton(_clock ?? _releaseClock);

        services
            .AddScimTestTransport()
            .AddScimResourceStore<HostContext>();

        services.AddScimProvider();
    }

    private void ConfigureHostContext(
        DbContextOptionsBuilder options
    )
    {
        options
            .UseSqlite(Database.ConnectionString, provider => provider.UseScim())
            .UseScimStore("MyApp_");

        if (_releaseChange is { } change)
        {
            options.AddInterceptors(change);
        }

        if (_bulkSubjectChange is { } rebind)
        {
            options.AddInterceptors(rebind);
        }

        if (_commitFault is { } fault)
        {
            options.AddInterceptors(fault);
        }
    }

    private void MapJourneyEndpoints(
        WebApplication app
    )
    {
        app
            .MapGroup("/scim/v2")
            .MapScimIdentities();

        app
            .MapGroup("/tenants/{tenant}/scim/v2")
            .MapScimIdentities();

        app
            .MapGroup("/lifecycle")
            .MapScimProvider([ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group]);

        app
            .MapGroup("/custom")
            .MapScimProvider([s_asset]);

        app
            .MapGroup("/badge-types")
            .MapScimProvider([s_capitalBadge, s_lowerBadge]);

        app
            .MapGroup("/comma")
            .MapScimProvider([s_personRecord]);

        app
            .MapGroup("/employee-keys")
            .MapScimProvider([s_employeeKeyUser]);

        app
            .MapGroup("/binary")
            .MapScimProvider([s_binaryAsset, s_binaryUser]);

        app
            .MapGroup("/memberships")
            .MapScimProvider([s_employee, s_site]);

        app
            .MapGroup("/escaped")
            .MapScimProvider([s_escaped, s_asset, s_percentZero]);

        app
            .MapGroup("/empty-resource-catalog")
            .MapScimProvider([]);

        app
            .MapGroup("/contact")
            .MapScimIdentities(resourceTypes: [s_contactUser]);

        app
            .MapGroup("/features")
            .MapScimProvider([ScimIdentityResourceTypes.User]);

        app.MapGet("/reference-document", () => Interlocked.Increment(ref _referenceFetches));
        app
            .MapGroup("/cache-proof")
            .MapScimProvider(
            [
                s_privateType,
                ScimDeviceResourceTypes.Device,
                ScimDeviceResourceTypes.EndpointApp,
            ]);
    }

    private Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string path,
        string principal,
        CancellationToken cancellationToken
    ) => SendConditionalAsync(
        method,
        path,
        principal,
        null,
        null,
        null,
        cancellationToken);

    private Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string path,
        string principal,
        string? body,
        CancellationToken cancellationToken
    ) => SendConditionalAsync(
        method,
        path,
        principal,
        body,
        null,
        null,
        cancellationToken);

    private async Task<HttpResponseMessage> SendConditionalAsync(
        HttpMethod method,
        string path,
        string principal,
        string? body,
        EntityTagHeaderValue? ifMatch,
        EntityTagHeaderValue? ifNoneMatch,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", principal);
        request.Headers.Accept.ParseAdd("application/json");
        if (ifMatch is not null)
        {
            request.Headers.IfMatch.Add(ifMatch);
        }

        if (ifNoneMatch is not null)
        {
            request.Headers.IfNoneMatch.Add(ifNoneMatch);
        }

        if (body is not null)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/scim+json");
        }

        return await Client.SendAsync(request, cancellationToken);
    }

    private static async Task<JsonDocument> ReadAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken
    ) => JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));

    /// <summary>Throws when an arranged step did not end with the expected outcome.</summary>
    private static void RequireOutcome<T>(
        T expected,
        T actual
    )
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException(
                "The arranged step ended with " + actual + " instead of " + expected + ".");
        }
    }

    /// <summary>Throws when an arranged step left two values equal that the case needs to differ.</summary>
    private static void RequireDifferent<T>(
        T unexpected,
        T actual
    )
    {
        if (EqualityComparer<T>.Default.Equals(unexpected, actual))
        {
            throw new InvalidOperationException("The arranged step left the value " + actual + " unchanged.");
        }
    }

    private sealed class SubjectBinding : IScimMeResolver
    {
        internal string? Id { get; set; }
        internal string? SubjectKey { get; set; }
        internal bool Redirect { get; set; }
        internal bool DelegateAuthorized { get; set; }
        internal bool OwnerMayRename { get; set; } = true;
        internal ScimResourceTypeDefinition Type { get; set; } = ScimIdentityResourceTypes.User;

        internal Action? AfterResolve { get; set; }

        public ValueTask<ScimMeBinding?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimProvisioningOperation operation,
            CancellationToken cancellationToken
        )
        {
            if (caller.Identity?.Name == "directory-client"
                || (caller.Identity?.Name == "profile-delegate" && !DelegateAuthorized))
            {
                return ValueTask.FromResult<ScimMeBinding?>(null);
            }

            var key = caller.Identity?.Name is "profile-owner" or "profile-delegate"
                ? "profile-owner"
                : SubjectKey;

            var binding = new ScimMeBinding("a", "a", Type, Id, Redirect) { SubjectKey = key };
            AfterResolve?.Invoke();

            return ValueTask.FromResult<ScimMeBinding?>(binding);
        }
    }

    private sealed class HostContext : DbContext
    {
        public HostContext(
            DbContextOptions<HostContext> options
        ) : base(options) { }
    }

    private sealed class Access : IScimProvisioningAccessResolver
    {
        private static readonly HashSet<string> s_journeyGrants = new(
            [
                "field-reader",
                "employee-key",
                "binary",
                "membership-bulk",
                "source-a",
                "source-b",
                "tenant-b",
                "escaped",
                "restricted",
                "certificate-parent",
                "cache",
                "cache-no-store",
                "features",
                "password-off",
            ],
            StringComparer.Ordinal);

        private static readonly Uri s_serviceBase = new("https://test.example/scim/v2");
        private readonly IHttpContextAccessor _http;
        private readonly SubjectBinding _subjects;

        public Access(
            IHttpContextAccessor http,
            SubjectBinding subjects
        )
        {
            _http = http;
            _subjects = subjects;
        }

        internal ScimLogicalWriteIdentity? LogicalWrite { get; set; }
        internal bool Strict { get; set; }
        internal Func<ReadOnlyMemory<byte>, ReadOnlyMemory<byte>>? ProtectWrite { get; set; }
        internal bool NoContent { get; set; }
        internal string? HiddenResponseField { get; set; }
        internal string? DeniedWritePath { get; set; }
        internal Func<CancellationToken, Task>? BeforeResolve { get; set; }
        internal Func<ScimResourceSnapshot, string, DateTimeOffset?>? Modified { get; set; }
        internal Uri? ServiceBase { get; set; }
        internal ScimServiceCapabilities? Capabilities { get; set; }
        internal string? HiddenDiscoveryField { get; set; }
        internal string CacheRevision { get; set; } = "1";
        internal ScimCompatibilityProfile Profile { get; set; }
        internal string? HiddenManagerId { get; set; }
        internal ScimManagerDisplayTargets? AllSearchManagers { get; set; }
        internal ScimManagerDisplayTargets? LimitedSearchManagers { get; set; }
        internal Action<string?>? BeforeReadGrant { get; set; }
        internal bool AllowDisplayName { get; set; } = true;
        internal string[]? Related { get; set; }
        internal Func<ScimFilterPath, JsonElement, bool>? RestrictsUriFilter { get; set; }
        internal bool HideBleAddressMode { get; set; }

        /// <summary>Lets the caller read the Bluetooth address mode but not write it.</summary>
        internal bool ProtectBleAddressMode { get; set; }

        internal bool HideRelatedIdentities { get; set; }
        internal bool HideMemberReferences { get; set; }
        internal bool HideManagerReferences { get; set; }

        public ValueTask<ScimProvisioningAccess?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        )
        {
            return BeforeResolve is { } before
                ? AwaitGrantAsync(before, caller, resourceType, operation, resourceId, cancellationToken)
                : ResolveGrant(caller, resourceType, operation, resourceId);
        }

        /// <summary>Gets the profile of the channel a caller runs as: the journey grants use the set profile.</summary>
        internal static ScimCompatibilityProfile ProfileOf(
            ClaimsPrincipal caller,
            HttpContext? http
        ) => http?.RequestServices.GetService<Access>() is { } access
            && s_journeyGrants.Contains(caller.Identity?.Name ?? string.Empty)
                ? access.Profile
                : ScimCompatibilityProfile.Default;

        private async ValueTask<ScimProvisioningAccess?> AwaitGrantAsync(
            Func<CancellationToken, Task> pending,
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId,
            CancellationToken cancellationToken
        )
        {
            await pending(cancellationToken);

            return await ResolveGrant(caller, resourceType, operation, resourceId);
        }

        private ValueTask<ScimProvisioningAccess?> ResolveGrant(
            ClaimsPrincipal caller,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId
        )
        {
            var name = caller.Identity?.Name;
            if (operation == ScimProvisioningOperation.Read)
            {
                BeforeReadGrant?.Invoke(resourceId);
            }

            var access = name switch
            {
                "badge-both" or "badge-lower" => ResolveBadgeGrant(name, resourceType),
                "directory-client" or "profile-owner" or "profile-delegate" => ResolveSubjectGrant(
                    name,
                    resourceType,
                    operation,
                    resourceId),
                "audit-common" or "audit-split" when operation == ScimProvisioningOperation.Search => ResolveAuditGrant(
                    name,
                    resourceType),
                "tenant-selector" => ResolveSelectedTenant(
                    Assert.IsType<HttpContext>(_http.HttpContext, exactMatch: false)
                        .Request,
                    name),
                { } journey when s_journeyGrants.Contains(journey) => ResolveJourneyGrant(journey, resourceId),
                _ => null,
            };

            return ValueTask.FromResult(access);
        }

        private static ScimProvisioningAccess? ResolveBadgeGrant(
            string name,
            ScimResourceTypeDefinition resourceType
        )
        {
            if (name == "badge-lower"
                && resourceType.Name != "badge")
            {
                return null;
            }

            return new ScimProvisioningAccess(
                new ScimProvisioningScope("a", "a", name),
                s_badgeBase,
                _ => true,
                (_, _) => true,
                (_, _) => true,
                new ScimSearchGrant(null, "badge-grant"));
        }

        private ScimProvisioningAccess? ResolveSubjectGrant(
            string name,
            ScimResourceTypeDefinition resourceType,
            ScimProvisioningOperation operation,
            string? resourceId
        )
        {
            var directory = name == "directory-client";
            var delegated = name == "profile-delegate";
            if (resourceType != ScimIdentityResourceTypes.User
                || operation is not (ScimProvisioningOperation.Read or ScimProvisioningOperation.Patch)
                || (!directory && (resourceId is null || resourceId != _subjects.Id))
                || (delegated && (!_subjects.DelegateAuthorized || operation != ScimProvisioningOperation.Read)))
            {
                return null;
            }

            var mayRename = !delegated && _subjects.OwnerMayRename;

            return new ScimProvisioningAccess(
                new ScimProvisioningScope("a", "a", name),
                s_serviceBase,
                schema => schema == ScimIdentitySchemas.User.Id,
                (_, field) => field is "id" or "schemas" or "userName"
                    || ((directory || name == "profile-owner") && field == "active")
                    || (!directory && field == "displayName"),
                (_, field) => directory
                    ? field == "active"
                    : mayRename && field == "displayName");
        }

        private static ScimProvisioningAccess ResolveAuditGrant(
            string name,
            ScimResourceTypeDefinition resourceType
        )
        {
            var group = resourceType.Name == "Group";
            var source = group && name == "audit-split"
                ? "b"
                : "a";

            return new ScimProvisioningAccess(
                new ScimProvisioningScope("a", source, name),
                s_serviceBase,
                _ => true,
                (_, _) => true,
                (_, _) => false,
                new ScimSearchGrant(null, "independent", new ScimSearchOptions { AllowIdenticalDuplicates = group }));
        }

        private ScimProvisioningAccess ResolveJourneyGrant(
            string name,
            string? resourceId
        )
        {
            var scope = new ScimProvisioningScope(
                name == "tenant-b"
                    ? "b"
                    : "a",
                name == "source-b"
                    ? "b"
                    : "a",
                name,
                relatedIds: Related);

            return new ScimProvisioningAccess(
                scope,
                name == "escaped"
                    ? new Uri("https://test.example/escaped")
                    : ServiceBase ?? s_serviceBase,
                schema => CanReadJourneySchema(name, schema),
                (schema, field) => CanReadJourneyField(name, resourceId, schema, field),
                (schema, field) => CanWriteJourneyField(name, schema, field),
                RestrictsUriFilter is not null
                || name is "employee-key" or "binary" or "cache" or "cache-no-store" or "features" or "escaped"
                    ? new ScimSearchGrant(null, "independent")
                    {
                        ManagerDisplayTargets = name == "cache"
                            ? AllSearchManagers
                            : LimitedSearchManagers,
                        RestrictsUriFilter = RestrictsUriFilter,
                    }
                    : null)
            {
                LogicalWrite = LogicalWrite,
                StrictWritePreconditions = Strict,
                PreferNoContentForPatch = NoContent,
                ProtectedWriteCommitment = ProtectWrite,
                RepresentationLastModified = Modified,
                PrivateResponseCache = name == "cache"
                    ? new ScimPrivateResponseCache(CacheRevision, (_, field) => field != "externalId", "X-Test-Grant")
                    : null,
            };
        }

        private bool CanReadJourneyField(
            string name,
            string? resourceId,
            string schema,
            string field
        ) => field != HiddenResponseField
            && (!HideBleAddressMode || schema != Bluetooth || field != "isRandom")
            && (!HideRelatedIdentities || field is not ("groups.value" or "groups.$ref" or "groups.type"))
            && (!HideMemberReferences || field != "members.$ref")
            && (!HideManagerReferences
                || schema != ScimIdentitySchemas.EnterpriseUser.Id
                || field is not ("manager.value" or "manager.$ref"))
            && (field != "displayName"
                || name is not ("source-a" or "cache-no-store")
                || resourceId is null
                || resourceId != HiddenManagerId)
            && (field != "displayName" || (name != "restricted" && (name != "cache" || AllowDisplayName)));

        private bool CanWriteJourneyField(
            string name,
            string schema,
            string field
        ) => field != DeniedWritePath
            && (name != "field-reader" || schema != s_details.Id || field != "colour")
            && (name != "restricted"
                || (field is not ("displayName" or "x509Certificates.value")
                    && (schema != JustWorks || field != "key")))
            && (name != "certificate-parent" || field != "x509Certificates")
            && ((!HideBleAddressMode && !ProtectBleAddressMode) || schema != Bluetooth || field != "isRandom");
    }

    private sealed class JourneyAuthentication : AuthenticationHandler<AuthenticationSchemeOptions>
    {
        public JourneyAuthentication(
            IOptionsMonitor<AuthenticationSchemeOptions> options,
            ILoggerFactory logger,
            UrlEncoder encoder
        ) : base(options, logger, encoder) { }

        /// <summary>Names the bearer scheme, which the provider requires of an anonymous caller's answer.</summary>
        protected override Task HandleChallengeAsync(
            AuthenticationProperties properties
        )
        {
            Response.Headers.WWWAuthenticate = "Bearer";
            return base.HandleChallengeAsync(properties);
        }

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var header = Request.Headers.Authorization.ToString();
            if (!header.StartsWith("Bearer ", StringComparison.Ordinal))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var principal = new ClaimsPrincipal(
                new ClaimsIdentity([new Claim(ClaimTypes.Name, header[7..]), .. ScimTestTokens.Valid()], Scheme.Name));

            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}
