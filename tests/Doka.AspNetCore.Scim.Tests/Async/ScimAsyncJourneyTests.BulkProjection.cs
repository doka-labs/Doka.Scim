using Doka.Scim.Protocol.Async;
using Doka.Scim.Protocol.Bulk;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private static readonly string[] s_bulkRequestSchemas = ["urn:ietf:params:scim:api:messages:2.0:BulkRequest"];

    [Theory]
    [InlineData(true, false, "inline")]
    [InlineData(false, true, null)]
    public async Task PostBulk_WaitedUnderSeparateSuccessBodyPolicies_ProjectsTheResponseByTheBulkPolicy(
        bool bulkBody,
        bool completionBody,
        string? responseName
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithSuccessBodyPoliciesAsync(bulkBody, completionBody, cancellationToken);

        // Act
        using var inline = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(CreateUserBulk("inline"))
            {
                Async = true,
                Wait = 10,
            },
            cancellationToken);

        var body = await ReadAsync(inline, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, inline.StatusCode);
        AssertCreatedPart(
            body
                .GetProperty("Operations")[0],
            "inline",
            responseName);
    }

    [Theory]
    [InlineData(true, false, null)]
    [InlineData(false, true, "deferred")]
    public async Task PostBulk_DeferredUnderSeparateSuccessBodyPolicies_ProjectsTheCompletionByTheCompletionPolicy(
        bool bulkBody,
        bool completionBody,
        string? responseName
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithSuccessBodyPoliciesAsync(bulkBody, completionBody, cancellationToken);

        // Act
        var txn = await AcceptAsync("Bulk", CreateUserBulk("deferred"), cancellationToken);
        var claims = await ScimSetCodec.VerifyAsync(
            await ResultAsync("AsyncResults/" + txn + "/0", cancellationToken),
            Authority.Issuer,
            Authority.Audience,
            _authority.Key);

        // Assert
        AssertCreatedPart(
            claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse),
            "deferred",
            responseName);
    }

    [Fact]
    public async Task PostBulk_UnresolvablePart_ReturnsACorrelatedFailureWithoutAnAsyncSubject()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(
                """
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
                 {"method":"POST","bulkId":"unroutable","path":42,"data":{}},
                 {"method":"POST","bulkId":"allowed","path":"/Users","data":{
                   "schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"survivor"}}]}
                """) { Async = true },
            cancellationToken);

        var parts = (await ReadAsync(response, cancellationToken)).GetProperty("Operations");
        using var created = await SendAsync(
            HttpMethod.Get,
            "Users/"
            + parts[1]
                .GetProperty("response")
                .GetProperty("id")
                .GetString(),
            cancellationToken);

        var user = await ReadAsync(created, cancellationToken);
        await using var di = App.Services.CreateAsyncScope();
        var deferred = await di
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimAsyncOperation>()
            .AnyAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Txn"));
        Assert.Equal(2, parts.GetArrayLength());
        Assert.Equal(
            "unroutable",
            parts[0]
                .GetProperty("bulkId")
                .GetString());

        Assert.Equal(
            "400",
            parts[0]
                .GetProperty("response")
                .GetProperty("status")
                .GetString());

        Assert.False(
            parts[0]
                .TryGetProperty("location", out _));

        Assert.Equal(
            "201",
            parts[1]
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "allowed",
            parts[1]
                .GetProperty("bulkId")
                .GetString());

        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        Assert.Equal(
            "survivor",
            user
                .GetProperty("userName")
                .GetString());

        Assert.False(deferred);
    }

    [Fact]
    public async Task PostBulk_WaitedWithAttributeSelection_ProjectsSuccessAndPreservesTheMandatoryError()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        _authority.CanRun = true;

        // Act
        using var result = await SendAsync(
            HttpMethod.Post,
            "Bulk?attributes=displayName",
            new AsyncSend(
                """
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
                 {"method":"POST","bulkId":"valid","path":"/Users","data":{
                   "schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"mira","displayName":"Mira"}},
                 {"method":"POST","bulkId":"invalid","path":"/Users","data":{
                   "schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"active":true}}]}
                """)
            {
                Async = true,
                Wait = 10,
            },
            cancellationToken);

        var envelope = await ReadAsync(result, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:BulkResponse",
            Assert
                .Single(
                    envelope
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        var operations = envelope.GetProperty("Operations");
        Assert.Equal(
            "201",
            operations[0]
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "valid",
            operations[0]
                .GetProperty("bulkId")
                .GetString());

        var user = operations[0]
            .GetProperty("response");

        Assert.Equal(
            "Mira",
            user
                .GetProperty("displayName")
                .GetString());

        Assert.False(user.TryGetProperty("userName", out _));
        Assert.Equal(
            "400",
            operations[1]
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "invalid",
            operations[1]
                .GetProperty("bulkId")
                .GetString());

        var error = operations[1]
            .GetProperty("response");

        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            Assert
                .Single(
                    error
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(
            "400",
            error
                .GetProperty("status")
                .GetString());

        Assert.False(
            string.IsNullOrEmpty(
                error
                    .GetProperty("detail")
                    .GetString()));
    }

    // WHY: Accepting the selected PATCH, restarting the host and reading the completion twice is one sequence; the
    // contract is that the completion keeps the original selection after the restart and stays the same token.
    [Theory]
    [InlineData("attributes=displayName,title")]
    [InlineData("excludedAttributes=userName")]
    public async Task PostBulk_DeferredSelectionAcrossRestart_RetainsTheResponseSelectionAndTheCompletion(
        string selection
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await CreateTitledUserAsync(cancellationToken);
        var payload = await SelectionPatchBulkAsync(id, cancellationToken);
        _authority.CompletionFeedScope = scope => scope.WithReadPolicy((_, field) => field != "title");

        // Act
        var directory = await AcceptAsync("Bulk?" + selection, payload, cancellationToken);
        await RestartRunnableAsync(cancellationToken);
        var location = "AsyncResults/" + directory + "/0";
        var token = await ResultAsync(location, cancellationToken);
        var repeated = await ResultAsync(location, cancellationToken);
        var claims = await ScimSetCodec.VerifyAsync(token, Authority.Issuer, Authority.Audience, _authority.Key);

        // Assert
        Assert.Equal(
            ScimSecurityEvents.BulkTransaction(directory, 0),
            claims
                .GetProperty("txn")
                .GetString());

        AssertSelectedPatchCompletion(
            claims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse),
            id,
            selection.StartsWith("excludedAttributes", StringComparison.Ordinal));

        Assert.Equal(token, repeated);
    }

    [Theory]
    [InlineData("attributes=displayName,title")]
    [InlineData("excludedAttributes=userName")]
    public async Task PostBulk_DeferredSelectionAcrossRestart_StoresTheWholePatchedUser(
        string selection
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await CreateTitledUserAsync(cancellationToken);
        var payload = await SelectionPatchBulkAsync(id, cancellationToken);
        _authority.CompletionFeedScope = scope => scope.WithReadPolicy((_, field) => field != "title");

        // Act
        var directory = await AcceptAsync("Bulk?" + selection, payload, cancellationToken);
        await RestartRunnableAsync(cancellationToken);
        await ResultAsync("AsyncResults/" + directory + "/0", cancellationToken);
        using var current = await SendAsync(HttpMethod.Get, "Users/" + id, cancellationToken);
        var user = await ReadAsync(current, cancellationToken);

        // Assert
        Assert.Equal(
            "mira",
            user
                .GetProperty("userName")
                .GetString());

        Assert.Equal(
            "InternalTitle",
            user
                .GetProperty("title")
                .GetString());

        Assert.Equal(
            "Mira",
            user
                .GetProperty("displayName")
                .GetString());
    }

    /// <summary>Starts the host again with separate success-body policies for Bulk responses and completions.</summary>
    private async Task RestartWithSuccessBodyPoliciesAsync(
        bool bulkBody,
        bool completionBody,
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(
            new AsyncHostOptions
            {
                IncludeSuccess = completionBody,
                Configure = builder
                    => builder.Services.AddSingleton(new ScimBulkOptions { IncludeSuccessResponses = bulkBody }),
            },
            cancellationToken);

        _authority.CanRun = true;
    }

    /// <summary>Starts the host again and lets its worker run the accepted work.</summary>
    private async Task RestartRunnableAsync(
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        _authority.CanRun = true;
        await StartAsync(cancellationToken);
    }

    private static string CreateUserBulk(
        string name
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = s_bulkRequestSchemas,
            Operations = new[]
            {
                new
                {
                    method = "POST",
                    path = "/Users",
                    bulkId = name,
                    data = new
                    {
                        schemas = new[] { ScimIdentitySchemas.User.Id },
                        userName = name,
                    },
                },
            },
        });

    private static void AssertCreatedPart(
        JsonElement part,
        string name,
        string? responseName
    )
    {
        Assert.Equal(
            "201",
            part
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            name,
            part
                .GetProperty("bulkId")
                .GetString());

        Assert.Equal(
            responseName,
            part.TryGetProperty("response", out var resource)
                ? resource
                    .GetProperty("userName")
                    .GetString()
                : null);
    }

    /// <summary>Creates the user whose title the completion feed may not read and returns its id.</summary>
    private async Task<string> CreateTitledUserAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"mira","title":"InternalTitle",
            "active":true}
            """,
            cancellationToken);

        if (created.StatusCode != HttpStatusCode.Created)
        {
            throw new InvalidOperationException("The arranged user was not created.");
        }

        return Assert.IsType<string>(
            (await ReadAsync(created, cancellationToken))
            .GetProperty("id")
            .GetString(),
            exactMatch: false);
    }

    /// <summary>Builds a Bulk request that patches the display name of the user under its current version.</summary>
    private async Task<string> SelectionPatchBulkAsync(
        string id,
        CancellationToken cancellationToken
    )
    {
        using var baseline = await SendAsync(HttpMethod.Get, "Users/" + id, cancellationToken);
        if (baseline.StatusCode != HttpStatusCode.OK)
        {
            throw new InvalidOperationException("The arranged user cannot be read.");
        }

        return JsonSerializer.Serialize(
            new
            {
                schemas = s_bulkRequestSchemas,
                Operations = new[]
                {
                    new
                    {
                        method = "PATCH",
                        path = "/Users/" + id,
                        version = Assert
                            .IsType<EntityTagHeaderValue>(baseline.Headers.ETag, exactMatch: false)
                            .ToString(),
                        data = new
                        {
                            schemas = s_patchSchemas,
                            Operations = new[]
                            {
                                new
                                {
                                    op = "replace",
                                    path = "displayName",
                                    value = "Mira",
                                },
                            },
                        },
                    },
                },
            });
    }

    private static void AssertSelectedPatchCompletion(
        JsonElement result,
        string id,
        bool activeSelected
    )
    {
        Assert.Equal(
            "200",
            result
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "PATCH",
            result
                .GetProperty("method")
                .GetString());

        Assert.EndsWith(
            "/Users/" + id,
            result
                .GetProperty("location")
                .GetString(),
            StringComparison.Ordinal);

        Assert.False(
            string.IsNullOrEmpty(
                result
                    .GetProperty("version")
                    .GetString()));

        var document = result.GetProperty("response");
        Assert.Equal(
            id,
            document
                .GetProperty("id")
                .GetString());

        Assert.Equal(
            "Mira",
            document
                .GetProperty("displayName")
                .GetString());

        Assert.False(document.TryGetProperty("title", out _));
        Assert.False(document.TryGetProperty("userName", out _));
        Assert.Equal(activeSelected, document.TryGetProperty("active", out _));
    }
}
