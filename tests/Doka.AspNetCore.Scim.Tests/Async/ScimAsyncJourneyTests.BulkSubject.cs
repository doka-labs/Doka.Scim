using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    [Theory]
    [InlineData("PUT", false, "200", HttpStatusCode.OK, "applied", 4)]
    [InlineData("PATCH", false, "200", HttpStatusCode.OK, "applied", 4)]
    [InlineData("DELETE", false, "204", HttpStatusCode.NotFound, null, 4)]
    [InlineData("PUT", true, "404", HttpStatusCode.OK, null, 3)]
    [InlineData("PATCH", true, "404", HttpStatusCode.OK, null, 3)]
    [InlineData("DELETE", true, "404", HttpStatusCode.OK, null, 3)]
    public async Task PostBulk_DeferredSubjectMutation_RechecksTheAcceptedIdentityBeforeExecution(
        string method,
        bool rebound,
        string completed,
        HttpStatusCode afterwards,
        string? displayName,
        int journaled
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await CreateUserAsync("self", cancellationToken);
        var other = await CreateUserAsync("other", cancellationToken);
        _authority.AliasSubject = id;
        _authority.AliasKey = "accepted-key";
        _authority.CanRun = false;
        var directory = await AcceptAsync("Bulk", SubjectMutationBulk(method, other), cancellationToken);
        if (rebound)
        {
            RebindSubject(method, other);
        }

        // Act
        _authority.CanRun = true;
        var direct = await ResultAsync("AsyncResults/" + directory + "/0", cancellationToken);
        var result = await ResultAsync("AsyncResults/" + directory + "/1", cancellationToken);
        using var current = await SendAsync(HttpMethod.Get, "Users/" + id, cancellationToken);
        var currentBody = await current.Content.ReadAsByteArrayAsync(cancellationToken);
        using var untouched = await SendAsync(HttpMethod.Get, "Users/" + other, cancellationToken);
        var otherBody = await untouched.Content.ReadAsByteArrayAsync(cancellationToken);
        await using var di = App.Services.CreateAsyncScope();
        var journal = await di
            .ServiceProvider
            .GetRequiredService<Host>()
            .Set<ScimJournalEntry>()
            .CountAsync(cancellationToken);

        // Assert
        var directClaims = await ScimSetCodec.VerifyAsync(direct, Authority.Issuer, Authority.Audience, _authority.Key);
        Assert.Equal(
            "200",
            directClaims
                .GetProperty("events")
                .GetProperty(ScimEventUris.AsyncResponse)
                .GetProperty("status")
                .GetString());

        var claims = await ScimSetCodec.VerifyAsync(result, Authority.Issuer, Authority.Audience, _authority.Key);
        var completion = claims
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse);

        Assert.Equal(
            method,
            completion
                .GetProperty("method")
                .GetString());

        Assert.Equal(
            completed,
            completion
                .GetProperty("status")
                .GetString());

        Assert.Equal(afterwards, current.StatusCode);
        Assert.Equal(displayName, SubjectDisplayName(current.IsSuccessStatusCode, currentBody));
        Assert.Equal(HttpStatusCode.OK, untouched.StatusCode);
        using var otherData = JsonDocument.Parse(otherBody);
        Assert.True(
            otherData
                .RootElement
                .GetProperty("active")
                .GetBoolean());

        Assert.False(otherData.RootElement.TryGetProperty("displayName", out _));
        Assert.Equal(journaled, journal);
    }

    [Fact]
    public async Task PostBulk_WaitedSubjectRebindsBeforeDisclosure_Returns404AndKeepsTheCommittedChange()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var id = await CreateUserAsync("waiting-subject", cancellationToken);
        _authority.AliasSubject = id;
        _authority.AliasKey = "accepted-key";
        _authority.CanRun = true;
        _authority.BeforeHistoricalGrant = _ => _authority.AliasKey = "different-key";

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "Bulk",
            new AsyncSend(
                """
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
                {"method":"PATCH","path":"/Me","data":{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
                "Operations":[{"op":"replace","path":"displayName","value":"committed-name"}]}}]}
                """)
            {
                Async = true,
                Wait = 10,
            },
            cancellationToken);

        var errorBody = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        using var read = await SendAsync(HttpMethod.Get, "Users/" + id, cancellationToken);
        var readBody = await read.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.False(response.Headers.Contains("Set-Txn"));
        using var error = JsonDocument.Parse(errorBody);
        Assert.False(error.RootElement.TryGetProperty("Operations", out _));
        Assert.DoesNotContain("committed-name", error.RootElement.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var current = JsonDocument.Parse(readBody);
        Assert.Equal(
            "committed-name",
            current
                .RootElement
                .GetProperty("displayName")
                .GetString());
    }

    /// <summary>Creates a user with only a user name and returns its id.</summary>
    private async Task<string> CreateUserAsync(
        string userName,
        CancellationToken cancellationToken
    )
    {
        using var response = await SendAsync(
            HttpMethod.Post,
            "Users",
            JsonSerializer.Serialize(
                new
                {
                    schemas = new[] { ScimIdentitySchemas.User.Id },
                    userName,
                }),
            cancellationToken);

        if (response.StatusCode != HttpStatusCode.Created)
        {
            throw new InvalidOperationException("The arranged user was not created.");
        }

        using var document = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));

        return document
                .RootElement
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The arranged user has no id.");
    }

    /// <summary>
    ///     Builds a Bulk request with an ordinary PATCH of the other user and a write of the caller's subject.
    /// </summary>
    private static string SubjectMutationBulk(
        string method,
        string other
    )
    {
        var operation = new JsonObject
        {
            ["method"] = method,
            ["path"] = "/Me",
        };

        if (method == "PUT")
        {
            operation["data"] = JsonNode.Parse(
                """
                {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"self","displayName":"applied"}
                """);
        }
        else if (method == "PATCH")
        {
            operation["data"] = JsonNode.Parse(
                """
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace",
                "path":"displayName","value":"applied"}]}
                """);
        }

        var ordinary = new JsonObject
        {
            ["method"] = "PATCH",
            ["path"] = "/Users/" + other,
            ["data"] = JsonNode.Parse(
                """
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace",
                "path":"active","value":true}]}
                """),
        };

        var body = new JsonObject
        {
            ["schemas"] = new JsonArray("urn:ietf:params:scim:api:messages:2.0:BulkRequest"),
            ["Operations"] = new JsonArray(ordinary, operation),
        };

        return body.ToJsonString();
    }

    /// <summary>
    ///     Lets the subject of the accepted write resolve to the other user, or lose its key, before it runs.
    /// </summary>
    private void RebindSubject(
        string method,
        string other
    )
    {
        if (method == "PATCH")
        {
            _authority.AliasKey = "reassigned-key";
        }
        else if (method == "DELETE")
        {
            _authority.AfterAliasResolution = () => _authority.AliasSubject = other;
        }
        else
        {
            _authority.AliasSubject = other;
        }
    }

    /// <summary>Reads the display name of the subject; a subject that was not found has none.</summary>
    private static string? SubjectDisplayName(
        bool found,
        byte[] body
    )
    {
        if (!found)
        {
            return null;
        }

        using var document = JsonDocument.Parse(body);

        return document.RootElement.TryGetProperty("displayName", out var name)
            ? name.GetString()
            : null;
    }
}
