namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string BulkMeMount = "/lifecycle/";
    private const string BulkMeActor = "source-a";

    private ChangeAfterBulkSubjectSave? _bulkSubjectChange;

    [Theory]
    [InlineData("PATCH", BulkMeActor)]
    [InlineData("PUT", BulkMeActor)]
    [InlineData("DELETE", BulkMeActor)]
    [InlineData("PATCH", "source-b")]
    [InlineData("PUT", "source-b")]
    [InlineData("DELETE", "source-b")]
    public async Task PostBulkMe_UnboundOrForeignCaller_Returns404WithoutDisclosingTheSubject(
        string verb,
        string caller
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var subjects = await CreateBulkMeSubjectsAsync(cancellationToken);
        App.Services.GetRequiredService<SubjectBinding>()
            .Id = caller == BulkMeActor
            ? null
            : subjects.Target;

        // Act
        using var refused = await SendAsync(
            HttpMethod.Post,
            BulkMeMount + "Bulk",
            caller,
            BulkMePacket(verb, null),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, refused.StatusCode);
        using var error = await ReadAsync(refused, cancellationToken);
        var operation = Assert.Single(
            error
                .RootElement
                .GetProperty("Operations")
                .EnumerateArray());

        Assert.Equal(
            "404",
            operation
                .GetProperty("status")
                .GetString());

        AssertSubjectAliasLocation(operation);
        Assert.DoesNotContain(subjects.Target, operation.GetRawText(), StringComparison.Ordinal);
        Assert.Equal("before", await ReadDisplayNameAsync(subjects.Target, cancellationToken));
    }

    [Theory]
    [InlineData("PATCH")]
    [InlineData("PUT")]
    public async Task WriteMe_BoundSubjectDirectly_ReturnsThePermanentUserLocation(
        string verb
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var subjects = await CreateBulkMeSubjectsAsync(cancellationToken);
        App.Services.GetRequiredService<SubjectBinding>()
            .Id = subjects.Target;

        // Act
        using var direct = await SendAsync(
            new HttpMethod(verb),
            BulkMeMount + "Me",
            BulkMeActor,
            BulkMeUpdate(verb),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, direct.StatusCode);
        Assert.Equal(subjects.Permanent, direct.Headers.Location?.AbsoluteUri);
        Assert.Equal("after", await ReadDisplayNameAsync(subjects.Target, cancellationToken));
    }

    [Theory]
    [InlineData("PATCH")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task PostBulkMe_StaleVersion_Returns412AtThePermanentLocationWithoutChanges(
        string verb
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var subjects = await CreateBulkMeSubjectsAsync(cancellationToken);
        App.Services.GetRequiredService<SubjectBinding>()
            .Id = subjects.Target;

        // Act
        using var stale = await SendAsync(
            HttpMethod.Post,
            BulkMeMount + "Bulk",
            BulkMeActor,
            BulkMePacket(verb, "W/\"stale\""),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, stale.StatusCode);
        using var conflict = await ReadAsync(stale, cancellationToken);
        var precondition = Assert.Single(
            conflict
                .RootElement
                .GetProperty("Operations")
                .EnumerateArray());

        Assert.Equal(
            "412",
            precondition
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            subjects.Permanent,
            precondition
                .GetProperty("location")
                .GetString());

        Assert.Equal("before", await ReadDisplayNameAsync(subjects.Target, cancellationToken));
    }

    [Theory]
    [InlineData("PATCH")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task PostBulkMe_SubjectRedirects_Returns308AtThePermanentLocationWithARedirectMessage(
        string verb
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var subjects = await CreateBulkMeSubjectsAsync(cancellationToken);
        var binding = App.Services.GetRequiredService<SubjectBinding>();
        binding.Id = subjects.Target;
        binding.Redirect = true;

        // Act
        using var redirected = await SendAsync(
            HttpMethod.Post,
            BulkMeMount + "Bulk",
            BulkMeActor,
            BulkMePacket(verb, null),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, redirected.StatusCode);
        using var envelope = await ReadAsync(redirected, cancellationToken);
        var operation = Assert.Single(
            envelope
                .RootElement
                .GetProperty("Operations")
                .EnumerateArray());

        Assert.Equal(
            "308",
            operation
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            subjects.Permanent,
            operation
                .GetProperty("location")
                .GetString());

        var message = operation.GetProperty("response");
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            Assert
                .Single(
                    message
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(
            "308",
            message
                .GetProperty("status")
                .GetString());

        Assert.Equal("before", await ReadDisplayNameAsync(subjects.Target, cancellationToken));
    }

    [Fact]
    public async Task PostBulkMe_SubjectReboundDuringResolution_Returns404WithoutDisclosingEitherUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var subjects = await CreateBulkMeSubjectsAsync(cancellationToken);
        var binding = App.Services.GetRequiredService<SubjectBinding>();
        binding.Id = subjects.Target;
        binding.AfterResolve = () =>
        {
            binding.AfterResolve = null;
            binding.Id = subjects.Other;
        };

        // Act
        using var rebound = await SendAsync(
            HttpMethod.Post,
            BulkMeMount + "Bulk",
            BulkMeActor,
            BulkMePacket("PATCH", null),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, rebound.StatusCode);
        using var aborted = await ReadAsync(rebound, cancellationToken);
        var rejected = Assert.Single(
            aborted
                .RootElement
                .GetProperty("Operations")
                .EnumerateArray());

        Assert.Equal(
            "404",
            rejected
                .GetProperty("status")
                .GetString());

        AssertSubjectAliasLocation(rejected);
        Assert.DoesNotContain(subjects.Target, rejected.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain(subjects.Other, rejected.GetRawText(), StringComparison.Ordinal);
        Assert.Equal("before", await ReadDisplayNameAsync(subjects.Target, cancellationToken));
        Assert.Equal("before", await ReadDisplayNameAsync(subjects.Other, cancellationToken));
    }

    // WHY: Rollback contract: when the subject is rebound after the bulk write was saved, the operation must answer 404
    // at the /Me address the client sent and leave both users unchanged.
    [Theory]
    [InlineData("PATCH")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task PostBulkMe_SubjectReboundAfterTheSave_Returns404AndKeepsBothUsers(
        string verb
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var subjects = await CreateBulkMeSubjectsAsync(cancellationToken);
        var binding = App.Services.GetRequiredService<SubjectBinding>();
        binding.Id = subjects.Target;
        var observedSave = false;
        _bulkSubjectChange = new ChangeAfterBulkSubjectSave(() =>
        {
            observedSave = true;
            binding.Id = subjects.Other;
        });

        // Act
        using var reboundAtCommit = await SendAsync(
            HttpMethod.Post,
            BulkMeMount + "Bulk",
            BulkMeActor,
            BulkMePacket(verb, null),
            cancellationToken);

        // Assert
        Assert.True(observedSave);
        Assert.Equal(HttpStatusCode.OK, reboundAtCommit.StatusCode);
        using var envelope = await ReadAsync(reboundAtCommit, cancellationToken);
        var operation = Assert.Single(
            envelope
                .RootElement
                .GetProperty("Operations")
                .EnumerateArray());

        Assert.Equal(
            "404",
            operation
                .GetProperty("status")
                .GetString());

        AssertSubjectAliasLocation(operation);
        Assert.DoesNotContain(subjects.Other, operation.GetRawText(), StringComparison.Ordinal);
        Assert.Equal("before", await ReadDisplayNameAsync(subjects.Target, cancellationToken));
        Assert.Equal("before", await ReadDisplayNameAsync(subjects.Other, cancellationToken));
    }

    /// <summary>Asserts that a failed /Me operation names the /Me address the client sent as its location.</summary>
    private static void AssertSubjectAliasLocation(
        JsonElement operation
    ) => Assert.Equal(
        BulkMeMount + "Me",
        new Uri(
            Assert.IsType<string>(
                operation
                    .GetProperty("location")
                    .GetString(),
                exactMatch: false)).AbsolutePath);

    [Theory]
    [InlineData("PATCH", "200")]
    [InlineData("PUT", "200")]
    [InlineData("DELETE", "204")]
    public async Task PostBulkMe_BoundSubject_ChangesOnlyThatUserAtItsPermanentLocation(
        string verb,
        string status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var subjects = await CreateBulkMeSubjectsAsync(cancellationToken);
        App.Services.GetRequiredService<SubjectBinding>()
            .Id = subjects.Target;

        // Act
        using var success = await SendAsync(
            HttpMethod.Post,
            BulkMeMount + "Bulk",
            BulkMeActor,
            BulkMePacket(verb, null),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, success.StatusCode);
        using var result = await ReadAsync(success, cancellationToken);
        var one = Assert.Single(
            result
                .RootElement
                .GetProperty("Operations")
                .EnumerateArray());

        Assert.Equal(
            status,
            one
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            subjects.Permanent,
            one
                .GetProperty("location")
                .GetString());

        Assert.Equal("before", await ReadDisplayNameAsync(subjects.Other, cancellationToken));
    }

    [Fact]
    public async Task PostBulkMe_DeleteBoundSubject_RemovesTheUserWithoutAResponse()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var subjects = await CreateBulkMeSubjectsAsync(cancellationToken);
        App.Services.GetRequiredService<SubjectBinding>()
            .Id = subjects.Target;

        // Act
        using var success = await SendAsync(
            HttpMethod.Post,
            BulkMeMount + "Bulk",
            BulkMeActor,
            BulkMePacket("DELETE", null),
            cancellationToken);

        // Assert
        using var result = await ReadAsync(success, cancellationToken);
        var one = result
            .RootElement
            .GetProperty("Operations")[0];

        Assert.False(one.TryGetProperty("response", out _));
        using var removed = await SendAsync(
            HttpMethod.Get,
            BulkMeMount + "Users/" + subjects.Target,
            BulkMeActor,
            cancellationToken);

        Assert.Equal(HttpStatusCode.NotFound, removed.StatusCode);
    }

    [Theory]
    [InlineData("PATCH")]
    [InlineData("PUT")]
    public async Task PostBulkMe_UpdateBoundSubject_ReturnsTheUpdatedUserAtItsPermanentLocation(
        string verb
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var subjects = await CreateBulkMeSubjectsAsync(cancellationToken);
        App.Services.GetRequiredService<SubjectBinding>()
            .Id = subjects.Target;

        // Act
        using var success = await SendAsync(
            HttpMethod.Post,
            BulkMeMount + "Bulk",
            BulkMeActor,
            BulkMePacket(verb, null),
            cancellationToken);

        // Assert
        using var result = await ReadAsync(success, cancellationToken);
        var resource = result
            .RootElement
            .GetProperty("Operations")[0]
            .GetProperty("response");

        Assert.Equal(
            subjects.Target,
            resource
                .GetProperty("id")
                .GetString());

        Assert.Equal(
            subjects.Permanent,
            resource
                .GetProperty("meta")
                .GetProperty("location")
                .GetString());

        Assert.Equal("after", await ReadDisplayNameAsync(subjects.Target, cancellationToken));
    }

    private async Task<BulkMeSubjects> CreateBulkMeSubjectsAsync(
        CancellationToken cancellationToken
    )
    {
        App.Services.GetRequiredService<Access>()
            .ServiceBase = new Uri("https://test.example/lifecycle");

        var target = await CreateBulkMeUserAsync("bound", cancellationToken);
        var other = await CreateBulkMeUserAsync("separate", cancellationToken);

        return new BulkMeSubjects(target, other, "https://test.example" + BulkMeMount + "Users/" + target);
    }

    private async Task<string> CreateBulkMeUserAsync(
        string userName,
        CancellationToken cancellationToken
    )
    {
        var (id, _) = await CreateResourceAsync(
            BulkMeMount + "Users",
            $$"""
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"{{userName}}","displayName":"before"}
            """,
            BulkMeActor,
            cancellationToken);

        return id;
    }

    private static string? BulkMeUpdate(
        string verb
    ) => verb switch
    {
        "PUT" =>
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"bound","displayName":"after"}""",
        "PATCH" => """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
            + """{"op":"replace","path":"displayName","value":"after"}]}""",
        _ => null,
    };

    private static string BulkMePacket(
        string verb,
        string? version
    )
    {
        var updated = BulkMeUpdate(verb);
        var body = updated is null
            ? string.Empty
            : ",\"data\":" + updated;

        var condition = version is null
            ? string.Empty
            : ",\"version\":" + JsonSerializer.Serialize(version);

        return $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[{"method":"{{verb}}",
            "path":"/Me"{{condition}}{{body}}}]}
            """;
    }

    private async Task<string?> ReadDisplayNameAsync(
        string id,
        CancellationToken cancellationToken
    )
    {
        using var response = await SendAsync(
            HttpMethod.Get,
            BulkMeMount + "Users/" + id,
            BulkMeActor,
            cancellationToken);

        RequireOutcome(HttpStatusCode.OK, response.StatusCode);
        using var document = await ReadAsync(response, cancellationToken);

        return document
            .RootElement
            .GetProperty("displayName")
            .GetString();
    }

    private sealed record BulkMeSubjects(
        string Target,
        string Other,
        string Permanent
    );

    private sealed class ChangeAfterBulkSubjectSave : SaveChangesInterceptor
    {
        private readonly Action _change;

        public ChangeAfterBulkSubjectSave(
            Action change
        )
        {
            _change = change;
        }

        public override ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData,
            int result,
            CancellationToken cancellationToken = default
        )
        {
            if (eventData
                    .Context
                    ?.ChangeTracker
                    .Entries<ScimJournalEntry>()
                    .Any(row => row.State == EntityState.Added)
                == true)
            {
                _change();
            }

            return ValueTask.FromResult(result);
        }
    }
}
