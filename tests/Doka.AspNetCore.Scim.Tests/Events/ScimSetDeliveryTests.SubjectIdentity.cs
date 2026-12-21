using System.Text.Json.Nodes;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    private const string AliasSubjectUri = "/directory/by-login/mira";

    [Theory]
    [InlineData("create", "record-1", "record-1")]
    [InlineData("create", null, "record-1")]
    [InlineData("put", "record-1", "record-1")]
    [InlineData("put", "record-1", null)]
    public async Task PostPush_SignedFullEventWithAMatchingOrAbsentIdentity_Returns202AndKeepsTheSubjectUri(
        string operation,
        string? subjectId,
        string? resourceId
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (id, token) = SignFullWithAlias(host, operation, subjectId, resourceId);

        // Act
        using var response = await host.PostSetAsync(token, cancellationToken);
        var content = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        var evidence = await host.Feeds.EvidenceAsync(host.Actor, "account", true, id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Empty(content);
        Assert.NotNull(evidence);
        Assert.Equal(AliasSubjectUri, evidence.SubjectUri);
    }

    [Theory]
    [InlineData("create", "record-1", "record-1")]
    [InlineData("create", null, "record-1")]
    [InlineData("put", "record-1", "record-1")]
    [InlineData("put", "record-1", null)]
    public async Task Process_AcceptedSignedFullEvent_HandsTheVerifiedSubjectAndResourceIdToTheHandler(
        string operation,
        string? subjectId,
        string? resourceId
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (id, token) = SignFullWithAlias(host, operation, subjectId, resourceId);
        using (var response = await host.PostSetAsync(token, cancellationToken))
        {
            response.EnsureSuccessStatusCode();
        }

        JsonElement verified = default;

        // Act
        var processed = await host.Feeds.ProcessAsync(
            host.Actor,
            "account",
            id,
            (claims, _) =>
            {
                verified = claims.Clone();
                return Task.FromResult(new ScimSetProcessingProof("applied"));
            },
            cancellationToken);

        // Assert
        Assert.True(processed);
        Assert.Equal(AliasSubjectUri, SubjectUri(verified));
        var resource = verified
            .GetProperty("events")
            .GetProperty("urn:ietf:params:scim:event:prov:" + operation + ":full")
            .GetProperty("data");

        Assert.Equal(resourceId is not null, resource.TryGetProperty("id", out var deliveredId));
        Assert.Equal(
            resourceId,
            deliveredId.ValueKind == JsonValueKind.Undefined
                ? null
                : deliveredId.GetString());
    }

    [Theory]
    [InlineData("create", "RECORD-1", "record-1")]
    [InlineData("put", "record-1", "RECORD-1")]
    public async Task PostPush_SignedFullEventWithADifferentlyCasedIdentity_Returns400InvalidRequestAndStoresNothing(
        string operation,
        string? subjectId,
        string? resourceId
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (id, token) = SignFullWithAlias(host, operation, subjectId, resourceId);

        // Act
        using var response = await host.PostSetAsync(token, cancellationToken);
        using var error = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));
        var evidence = await host.Feeds.EvidenceAsync(host.Actor, "account", true, id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_request", Text(error.RootElement, "err"));
        Assert.Null(evidence);
    }

    [Theory]
    [InlineData("create", "RECORD-1", "record-1")]
    [InlineData("put", "record-1", "RECORD-1")]
    public async Task Process_RejectedSignedFullEvent_ReturnsFalseWithoutInvokingTheHandler(
        string operation,
        string? subjectId,
        string? resourceId
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var (id, token) = SignFullWithAlias(host, operation, subjectId, resourceId);
        using (var response = await host.PostSetAsync(token, cancellationToken))
        {
            Arranged(response.StatusCode == HttpStatusCode.BadRequest, "the event was rejected");
        }

        // Act
        var processed = await host.Feeds.ProcessAsync(
            host.Actor,
            "account",
            id,
            (_, _) => throw new InvalidOperationException("Rejected event reached the application."),
            cancellationToken);

        // Assert
        Assert.False(processed);
    }

    private static (string Id, string Token) SignFullWithAlias(
        SetHost host,
        string operation,
        string? subjectId,
        string? resourceId
    )
    {
        var id = "full-" + operation + "-with-alias";
        var subject = new JsonObject
        {
            ["format"] = "scim",
            ["uri"] = AliasSubjectUri,
        };

        if (subjectId is not null)
        {
            subject["id"] = subjectId;
        }

        var data = new JsonObject
        {
            ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id),
            ["userName"] = "mira",
            ["meta"] = new JsonObject
            {
                ["resourceType"] = "User",
                ["location"] = "https://sender.example/scim/v2/Users/record-1",
            },
        };

        if (resourceId is not null)
        {
            data["id"] = resourceId;
        }

        var claims = new JsonObject
        {
            ["iss"] = "issuer",
            ["aud"] = "audience",
            ["jti"] = id,
            ["iat"] = host
                .Clock
                .GetUtcNow()
                .ToUnixTimeSeconds(),
            ["sub_id"] = subject,
            ["events"] = new JsonObject
            {
                ["urn:ietf:params:scim:event:prov:" + operation + ":full"] = new JsonObject { ["data"] = data },
            },
        };

        var token = new JsonWebTokenHandler().CreateToken(
            claims.ToJsonString(),
            host.Signing,
            new Dictionary<string, object> { ["typ"] = "secevent+jwt" });

        return (id, token);
    }
}
