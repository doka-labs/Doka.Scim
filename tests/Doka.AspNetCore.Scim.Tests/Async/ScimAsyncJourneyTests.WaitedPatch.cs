using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string ReactivatePatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","path":"active",
        "value":true}]}
        """;

    [Fact]
    public async Task PatchUser_WaitedOnAMinimalConnection_Returns204WithTheCommittedValidatorAndLocation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, created) = await CreateMinimalPatchUserAsync(cancellationToken);

        // Act
        using var waited = await SendAsync(
            HttpMethod.Patch,
            target,
            new AsyncSend(DeactivatePatch)
            {
                Async = true,
                Actor = "minimal-patch",
                Wait = 10,
            },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, waited.StatusCode);
        Assert.Empty(await waited.Content.ReadAsByteArrayAsync(cancellationToken));
        using var read = await SendAsync(
            HttpMethod.Get,
            target,
            new AsyncSend { Actor = "minimal-patch" },
            cancellationToken);

        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.NotNull(read.Headers.ETag);
        Assert.Equal(read.Headers.ETag, waited.Headers.ETag);
        Assert.NotEqual(created.Tag, waited.Headers.ETag);
        Assert.Equal(created.Location, waited.Content.Headers.ContentLocation);
        Assert.Contains("Accept", waited.Headers.Vary);
        Assert.Contains("Accept-Encoding", waited.Headers.Vary);
    }

    [Fact]
    public async Task PatchUser_WaitedOnAMinimalConnection_CommitsThePatch()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, _) = await CreateMinimalPatchUserAsync(cancellationToken);

        // Act
        using var waited = await SendAsync(
            HttpMethod.Patch,
            target,
            new AsyncSend(DeactivatePatch)
            {
                Async = true,
                Actor = "minimal-patch",
                Wait = 10,
            },
            cancellationToken);

        // Assert
        using var read = await SendAsync(
            HttpMethod.Get,
            target,
            new AsyncSend { Actor = "minimal-patch" },
            cancellationToken);

        using var stored = JsonDocument.Parse(await read.Content.ReadAsByteArrayAsync(cancellationToken));
        Assert.False(
            stored
                .RootElement
                .GetProperty("active")
                .GetBoolean());
    }

    [Fact]
    public async Task PatchUser_ConditionOnTheWaitedValidator_Returns204WithANewValidator()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, _) = await CreateMinimalPatchUserAsync(cancellationToken);
        using var waited = await SendAsync(
            HttpMethod.Patch,
            target,
            new AsyncSend(DeactivatePatch)
            {
                Async = true,
                Actor = "minimal-patch",
                Wait = 10,
            },
            cancellationToken);

        // Act
        using var updated = await SendAsync(
            HttpMethod.Patch,
            target,
            new AsyncSend(ReactivatePatch)
            {
                Actor = "minimal-patch",
                Condition = Assert
                    .IsType<EntityTagHeaderValue>(waited.Headers.ETag, exactMatch: false)
                    .ToString(),
            },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, updated.StatusCode);
        Assert.NotEqual(waited.Headers.ETag, updated.Headers.ETag);
    }

    [Fact]
    public async Task PatchUser_WaitedWithAttributeSelection_ReturnsOnlyTheSelectedAttributes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, _) = await CreateMinimalPatchUserAsync(cancellationToken);

        // Act
        using var projected = await SendAsync(
            HttpMethod.Patch,
            target + "?attributes=id,active",
            new AsyncSend(DeactivatePatch)
            {
                Async = true,
                Actor = "minimal-patch",
                Wait = 10,
            },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, projected.StatusCode);
        using var selected = JsonDocument.Parse(await projected.Content.ReadAsByteArrayAsync(cancellationToken));
        Assert.Equal(
            target["Users/".Length..],
            selected
                .RootElement
                .GetProperty("id")
                .GetString());

        Assert.False(
            selected
                .RootElement
                .GetProperty("active")
                .GetBoolean());

        Assert.False(selected.RootElement.TryGetProperty("userName", out _));
    }

    [Fact]
    public async Task PatchUser_DeferredWithAStaleValidator_Returns202WithATransaction()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreateActiveBobAsync(cancellationToken);

        // Act
        using var pending = await SendAsync(
            HttpMethod.Patch,
            target,
            new AsyncSend(DeactivatePatch)
            {
                Async = true,
                Condition = "\"stale\"",
            },
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, pending.StatusCode);
        Assert.Single(pending.Headers.GetValues("Set-Txn"));
    }

    [Fact]
    public async Task PatchUser_DeferredWithAStaleValidator_CompletesWithA412Error()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreateActiveBobAsync(cancellationToken);
        var txn = await AcceptStalePatchAsync(target, cancellationToken);

        // Act
        var token = await ResultAsync("AsyncResults/" + txn, cancellationToken);

        // Assert
        var claims = await ScimSetCodec.VerifyAsync(token, Authority.Issuer, Authority.Audience, _authority.Key);
        var operation = claims
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse);

        Assert.Equal(
            "412",
            operation
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "412",
            operation
                .GetProperty("response")
                .GetProperty("status")
                .GetString());
    }

    // WHY: Rollback contract: the deferred patch with a stale validator commits only its error completion, so the user
    // stays active after the completion is issued.
    [Fact]
    public async Task PatchUser_DeferredWithAStaleValidator_LeavesTheUserUnchanged()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreateActiveBobAsync(cancellationToken);

        // Act
        var txn = await AcceptStalePatchAsync(target, cancellationToken);
        await ResultAsync("AsyncResults/" + txn, cancellationToken);

        // Assert
        using var read = await SendAsync(HttpMethod.Get, target, cancellationToken);
        using var stored = JsonDocument.Parse(await read.Content.ReadAsByteArrayAsync(cancellationToken));
        Assert.True(
            stored
                .RootElement
                .GetProperty("active")
                .GetBoolean());
    }

    private async Task<(string Target, (EntityTagHeaderValue? Tag, Uri? Location) Created)> CreateMinimalPatchUserAsync(
        CancellationToken cancellationToken
    )
    {
        _authority.CanRun = true;
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            new AsyncSend(
                """
                {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"waited","active":true}
                """) { Actor = "minimal-patch" },
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);

        return ("Users/"
            + Assert
                .IsType<Uri>(created.Headers.Location, exactMatch: false)
                .Segments
                .Last(), (created.Headers.ETag, created.Headers.Location));
    }

    private async Task<string> CreateActiveBobAsync(
        CancellationToken cancellationToken
    )
    {
        _authority.CanRun = true;
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"bob","active":true}
            """,
            cancellationToken);

        return "Users/"
            + Assert
                .IsType<Uri>(created.Headers.Location, exactMatch: false)
                .Segments
                .Last();
    }

    private async Task<string> AcceptStalePatchAsync(
        string target,
        CancellationToken cancellationToken
    )
    {
        using var pending = await SendAsync(
            HttpMethod.Patch,
            target,
            new AsyncSend(DeactivatePatch)
            {
                Async = true,
                Condition = "\"stale\"",
            },
            cancellationToken);

        return pending
            .Headers
            .GetValues("Set-Txn")
            .Single();
    }
}
