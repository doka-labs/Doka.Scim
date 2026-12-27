using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Bulk;

namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkPartResultTests
{
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string BulkResponseSchema = "urn:ietf:params:scim:api:messages:2.0:BulkResponse";
    private const string PasswordText = "Correct-Horse-93!";

    private const string Create = $$$"""
        {"method":"POST","path":"/Users","bulkId":"new","data":{"schemas":["{{{UserSchema}}}"],"userName":"created"}}
        """;

    private static readonly string[] s_envelopeMembers = ["schemas", "Operations"];
    private static readonly string[] s_createdMembers = ["status", "method", "bulkId", "location", "version"];
    private static readonly string[] s_updatedMembers = ["status", "method", "location", "version"];
    private static readonly string[] s_deletedMembers = ["status", "method", "location"];
    private static readonly string[] s_failedMembers = ["status", "method", "location", "response"];
    private static readonly string[] s_errorMembers = ["schemas", "status", "detail"];
    private static readonly string[] s_minimalMembers = ["id", "schemas"];
    private static readonly string[] s_userMembers = ["displayName", "id", "meta", "schemas", "userName"];
    private static readonly string[] s_metaMembers = ["created", "lastModified", "location", "resourceType", "version"];

    [Fact]
    public async Task PostBulk_SuccessResponsesOmittedByTheHost_ReturnsEveryPartResultWithoutAResponseMember()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Omitting(), cancellationToken);
        var id = await CreateAsync(host, cancellationToken);

        // Act
        var envelope = await BulkAsync(
            host,
            Create
            + ","
            + Patch(id, "displayName", "Shown", null)
            + ","
            + Replace(id, "replaced", "")
            + ","
            + Delete(id),
            cancellationToken);

        var operations = envelope.GetProperty("Operations");
        var (createdStatus, created) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users/"
            + Assert
                .IsType<string>(Text(operations[0], "location"), exactMatch: false)
                .Split('/')[^1],
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, createdStatus);
        Assert.Equal(s_envelopeMembers, Members(envelope));
        Assert.Equal(
            BulkResponseSchema,
            Assert
                .Single(
                    envelope
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal((string[])["201", "200", "200", "204"], Statuses(operations));
        Assert.Equal((string[])["POST", "PATCH", "PUT", "DELETE"], Methods(operations));
        Assert.Equal(s_createdMembers, Members(operations[0]));
        Assert.Equal(s_updatedMembers, Members(operations[1]));
        Assert.Equal(s_updatedMembers, Members(operations[2]));
        Assert.Equal(s_deletedMembers, Members(operations[3]));
        Assert.Equal("new", Text(operations[0], "bulkId"));
        Assert.Equal(Text(created.GetProperty("meta"), "location"), Text(operations[0], "location"));
        Assert.Equal(Text(created.GetProperty("meta"), "version"), Text(operations[0], "version"));
        Assert.Equal(ScimProviderTestPolicy.ServiceBase + "/Users/" + id, Text(operations[1], "location"));
        Assert.NotEqual(Text(operations[1], "version"), Text(operations[2], "version"));
        Assert.DoesNotContain("\"response\"", envelope.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task PostBulk_SuccessResponsesOmittedByTheHost_KeepsTheErrorResponseOfAFailedPart()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(Omitting(), cancellationToken);
        var id = await CreateAsync(host, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Act
        var envelope = await BulkAsync(
            host,
            Patch(id, "displayName", "Rejected", "W/\"obsolete\"") + "," + Patch(id, "nickName", "Nick", null),
            cancellationToken);

        var operations = envelope.GetProperty("Operations");
        var error = operations[0]
            .GetProperty("response");

        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal((string[])["412", "200"], Statuses(operations));
        Assert.Equal(s_failedMembers, Members(operations[0]));
        Assert.Equal(s_errorMembers, Members(error));
        Assert.Equal(
            ScimProviderTestHost.ErrorSchema,
            Assert
                .Single(
                    error
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal("412", Text(error, "status"));
        Assert.Equal("A request precondition was not met.", Text(error, "detail"));
        Assert.Equal(s_updatedMembers, Members(operations[1]));
        Assert.False(after.TryGetProperty("displayName", out _));
        Assert.Equal("Nick", Text(after, "nickName"));
        Assert.Equal(journal + 1, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostBulk_SuccessResponsesKeptByTheHost_EmbedsTheResourceOfEveryWrite(
        bool registered
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            BulkOptions = registered
                ? new ScimBulkOptions { IncludeSuccessResponses = true }
                : null,
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, cancellationToken);

        // Act
        var envelope = await BulkAsync(
            host,
            Create + "," + Patch(id, "displayName", "Shown", null) + "," + Replace(id, "replaced", ""),
            cancellationToken);

        var operations = envelope.GetProperty("Operations");

        // Assert
        Assert.Equal((string[])["201", "200", "200"], Statuses(operations));
        Assert.Equal([.. s_createdMembers, "response"], Members(operations[0]));
        Assert.Equal([.. s_updatedMembers, "response"], Members(operations[1]));
        Assert.Equal([.. s_updatedMembers, "response"], Members(operations[2]));
        Assert.Equal(
            "created",
            Text(
                operations[0]
                    .GetProperty("response"),
                "userName"));

        Assert.Equal(
            "Shown",
            Text(
                operations[1]
                    .GetProperty("response"),
                "displayName"));

        Assert.Equal(
            "replaced",
            Text(
                operations[2]
                    .GetProperty("response"),
                "userName"));

        Assert.All(
            operations.EnumerateArray(),
            operation => Assert.Equal(
                Text(operation, "version"),
                Text(
                    operation
                        .GetProperty("response")
                        .GetProperty("meta"),
                    "version")));
    }

    [Fact]
    public async Task PostBulk_PatchWhileTheHostPrefersNoContent_Returns200WithTheResource()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { PreferNoContentForPatch = true };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, cancellationToken);
        await ArrangeNoContentPatchAsync(host, id, cancellationToken);

        // Act
        var envelope = await BulkAsync(host, Patch(id, "displayName", "Shown", null), cancellationToken);
        var operation = envelope
            .GetProperty("Operations")[0];

        var resource = operation.GetProperty("response");

        // Assert
        Assert.Equal("200", Text(operation, "status"));
        Assert.Equal([.. s_updatedMembers, "response"], Members(operation));
        Assert.Equal(id, Text(resource, "id"));
        Assert.Equal("Shown", Text(resource, "displayName"));
        Assert.Equal(Text(operation, "version"), Text(resource.GetProperty("meta"), "version"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostBulk_Delete_Returns204WithoutAResponseMember(
        bool preferNoContentForPatch
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { PreferNoContentForPatch = preferNoContentForPatch };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, cancellationToken);

        // Act
        var envelope = await BulkAsync(host, Delete(id), cancellationToken);
        var operation = envelope
            .GetProperty("Operations")[0];

        using var after = await host.SendAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal("204", Text(operation, "status"));
        Assert.Equal(s_deletedMembers, Members(operation));
        Assert.Equal(ScimProviderTestPolicy.ServiceBase + "/Users/" + id, Text(operation, "location"));
        Assert.DoesNotContain("\"response\"", envelope.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, after.StatusCode);
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PATCH")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    [InlineData("PATCH-412")]
    public async Task PostBulk_AnyPartResult_ReturnsNoValidatorOfThePartOnTheBulkResponse(
        string kind
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            RepresentationLastModified = (_, _) => DateTimeOffset.UnixEpoch.AddDays(20000),
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, cancellationToken);
        var operation = kind switch
        {
            "POST" => Create,
            "PATCH" => Patch(id, "displayName", "Shown", null),
            "PUT" => Replace(id, "replaced", ""),
            "DELETE" => Delete(id),
            _ => Patch(id, "displayName", "Rejected", "W/\"obsolete\""),
        };

        // Act
        using var response = await host.SendAsync(HttpMethod.Post, "/Bulk", cancellationToken, Envelope(operation));
        using var body = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));
        var part = body
            .RootElement
            .GetProperty("Operations")[0];

        var headers = response
            .Headers
            .Concat(response.Content.Headers)
            .Select(header => header.Key)
            .ToArray();

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(kind is "DELETE" or "PATCH-412", !part.TryGetProperty("version", out _));
        Assert.Null(response.Headers.ETag);
        Assert.Null(response.Content.Headers.LastModified);
        Assert.DoesNotContain("ETag", headers, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("Last-Modified", headers, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("Content-Location", headers, StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain("Location", headers, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task PostUser_Create_ReturnsTheVersionOfTheUserAsETag()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Post,
            "/Users",
            cancellationToken,
            $$"""{"schemas":["{{UserSchema}}"],"userName":"single"}""");

        using var body = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(Text(body.RootElement.GetProperty("meta"), "version"), response.Headers.ETag?.ToString());
    }
}
