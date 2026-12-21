using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string PrivateCompletionName = "completion-field-value";
    private const string PrivateCompletionDepartment = "completion-schema-value";

    private static readonly (string Grant, string Feed, bool FieldVisible, bool SchemaVisible)[]
        s_completionReadRights =
        [
            ("allow", "allow", true, true),
            ("field", "allow", false, true),
            ("allow", "field", false, true),
            ("schema", "allow", true, false),
            ("allow", "schema", true, false),
            ("field", "schema", false, false),
            ("allow", "absent", true, true),
            ("field", "absent", false, true),
        ];

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string, string, bool, bool> CompletionReadRights { get; } = new(
        s_completionReadRights.Select(row => (row.Grant, row.Feed, row.FieldVisible, row.SchemaVisible)));

    public static TheoryData<string, string> CompletionReadScopes { get; } =

        // WHY: The theory rows keep their explicit projection instead of a spread.
        // ReSharper disable once UseCollectionExpression
        new(s_completionReadRights.Select(row => (row.Grant, row.Feed)));

    [Theory]
    [MemberData(nameof(CompletionReadScopes))]
    public async Task GetAsyncResult_PatchUnderRestrictedReadRights_Completes200ForTheSubscriber(
        string grant,
        string feed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var queued = await QueueRestrictedCompletionPatchAsync(grant, feed, cancellationToken);

        // Act
        var completion = await ReadSignedCompletionAsync(queued.Result, cancellationToken);

        // Assert
        Assert.Equal(
            "200",
            completion
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "subscriber",
            completion
                .GetProperty("response")
                .GetProperty("userName")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(CompletionReadScopes))]
    public async Task GetUser_AfterAPatchUnderRestrictedReadRights_HasEveryWrittenValue(
        string grant,
        string feed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var queued = await QueueRestrictedCompletionPatchAsync(grant, feed, cancellationToken);
        await ResultAsync(queued.Result, cancellationToken);

        // Act
        using var fetched = await SendAsync(HttpMethod.Get, queued.Path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, fetched.StatusCode);
        var direct = await ReadAsync(fetched, cancellationToken);
        Assert.Equal(
            PrivateCompletionName,
            direct
                .GetProperty("displayName")
                .GetString());

        Assert.Equal(
            PrivateCompletionDepartment,
            direct
                .GetProperty(ScimIdentitySchemas.EnterpriseUser.Id)
                .GetProperty("department")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(CompletionReadRights))]
    public async Task GetAsyncResult_PatchUnderRestrictedReadRights_ReleasesOnlyWhatGrantAndFeedBothAllow(
        string grant,
        string feed,
        bool fieldVisible,
        bool schemaVisible
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var queued = await QueueRestrictedCompletionPatchAsync(grant, feed, cancellationToken);

        // Act
        var jwt = await ResultAsync(queued.Result, cancellationToken);

        // Assert
        var claims = await ScimSetCodec.VerifyAsync(jwt, Authority.Issuer, Authority.Audience, _authority.Key);
        var enterprise = ScimIdentitySchemas.EnterpriseUser.Id;
        var document = claims
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse)
            .GetProperty("response");

        Assert.Equal(fieldVisible, document.TryGetProperty("displayName", out _));
        Assert.Equal(schemaVisible, document.TryGetProperty(enterprise, out _));
        Assert.Equal(
            schemaVisible,
            document
                .GetProperty("schemas")
                .EnumerateArray()
                .Any(id => id.ValueEquals(enterprise)));

        Assert.Equal(
            fieldVisible,
            claims
                .GetRawText()
                .Contains(PrivateCompletionName, StringComparison.Ordinal));

        Assert.Equal(
            schemaVisible,
            claims
                .GetRawText()
                .Contains(PrivateCompletionDepartment, StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(CompletionReadRights))]
    public async Task GetAsyncResult_PatchUnderRestrictedReadRights_MatchesTheReadValidatorOnlyWhenNothingIsWithheld(
        string grant,
        string feed,
        bool fieldVisible,
        bool schemaVisible
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var queued = await QueueRestrictedCompletionPatchAsync(grant, feed, cancellationToken);

        // Act
        var completion = await ReadSignedCompletionAsync(queued.Result, cancellationToken);

        // Assert
        using var fetched = await SendAsync(HttpMethod.Get, queued.Path, cancellationToken);
        var tag = completion
            .GetProperty("version")
            .GetString();

        Assert.Equal(
            tag,
            completion
                .GetProperty("response")
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());

        Assert.Equal(
            fieldVisible && schemaVisible,
            tag
            == Assert
                .IsType<EntityTagHeaderValue>(fetched.Headers.ETag, exactMatch: false)
                .ToString());
    }

    private static Func<ScimProvisioningScope, ScimProvisioningScope> RestrictCompletionRead(
        string mode
    ) => mode switch
    {
        "field" => scope
            => scope.WithReadPolicy((schema, field) => schema != ScimIdentitySchemas.User.Id || field != "displayName"),
        "schema" => scope => scope.WithSchemaReadPolicy(schema => schema != ScimIdentitySchemas.EnterpriseUser.Id),
        _ => scope => scope,
    };

    /// <summary>
    /// Restricts the completion grant and feed reads as given, creates a user, and queues a conditional patch of its
    /// display name and enterprise department.
    /// </summary>
    private async Task<RestrictedCompletionPatch> QueueRestrictedCompletionPatchAsync(
        string grant,
        string feed,
        CancellationToken cancellationToken
    )
    {
        var enterprise = ScimIdentitySchemas.EnterpriseUser.Id;
        _authority.CompletionGrantScope = RestrictCompletionRead(grant);
        _authority.CompletionFeedScope = RestrictCompletionRead(feed);
        _authority.OmitCompletionFeed = feed == "absent";
        _authority.CanRun = true;
        var body = JsonSerializer.Serialize(
            new Dictionary<string, object>
            {
                ["schemas"] = new[] { ScimIdentitySchemas.User.Id, enterprise },
                ["userName"] = "subscriber",
                ["displayName"] = "prior",
                [enterprise] = new { department = "prior" },
            });

        using var created = await SendAsync(HttpMethod.Post, "Users", body, cancellationToken);
        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        var path = "Users/"
            + (await ReadAsync(created, cancellationToken))
            .GetProperty("id")
            .GetString();

        using var original = await SendAsync(HttpMethod.Get, path, cancellationToken);
        RequireOutcome(HttpStatusCode.OK, original.StatusCode);
        var patch = JsonSerializer.Serialize(
            new
            {
                schemas = s_patchSchemas,
                Operations = new[]
                {
                    new
                    {
                        op = "replace",
                        path = "displayName",
                        value = PrivateCompletionName,
                    },
                    new
                    {
                        op = "replace",
                        path = enterprise + ":department",
                        value = PrivateCompletionDepartment,
                    },
                },
            });

        using var queued = await SendAsync(
            HttpMethod.Patch,
            path,
            new AsyncSend(patch)
            {
                Async = true,
                Condition = Assert
                    .IsType<EntityTagHeaderValue>(original.Headers.ETag, exactMatch: false)
                    .ToString(),
            },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Accepted, queued.StatusCode);

        return new RestrictedCompletionPatch(
            path,
            "AsyncResults/"
            + queued
                .Headers
                .GetValues("Set-Txn")
                .Single());
    }

    private sealed record RestrictedCompletionPatch(
        string Path,
        string Result
    );
}
