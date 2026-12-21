using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string DeferredRename =
        """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
        + """{"op":"replace","path":"displayName","value":"Deferred"}]}""";

    [Fact]
    public async Task PatchUser_DeferredUnderAnIfMatchObsoleteAtExecution_StoresNeitherJournalNorDeliveryRow()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithDeliveryAsync(cancellationToken);
        var (target, version) = await ArrangeDeliveredUserAsync(cancellationToken);
        using var overtaking = await SendAsync(
            HttpMethod.Patch,
            target,
            """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
            + """{"op":"replace","path":"displayName","value":"Overtaking"}]}""",
            cancellationToken);

        var counts = await StoredEffectsAsync(cancellationToken);
        _authority.CanRun = true;

        // Act
        using var pending = await SendAsync(
            HttpMethod.Patch,
            target,
            new AsyncSend(DeferredRename)
            {
                Async = true,
                Condition = version,
            },
            cancellationToken);

        var completion = await CompletionAsync(pending, cancellationToken);
        using var read = await SendAsync(HttpMethod.Get, target, cancellationToken);
        using var stored = JsonDocument.Parse(await read.Content.ReadAsByteArrayAsync(cancellationToken));
        var error = completion.GetProperty("response");

        // Assert
        Assert.Equal(HttpStatusCode.OK, overtaking.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, pending.StatusCode);
        Assert.Equal(
            "412",
            completion
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "412",
            error
                .GetProperty("status")
                .GetString());

        Assert.False(error.TryGetProperty("scimType", out _));
        Assert.Equal(
            "A request precondition was not met.",
            error
                .GetProperty("detail")
                .GetString());

        Assert.Equal(
            "Overtaking",
            stored
                .RootElement
                .GetProperty("displayName")
                .GetString());

        Assert.Equal(overtaking.Headers.ETag, read.Headers.ETag);
        Assert.Equal(counts, await StoredEffectsAsync(cancellationToken));
    }

    [Fact]
    public async Task PatchUser_DeferredUnderAnIfMatchCurrentAtExecution_StoresOneJournalAndOneDeliveryRow()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await RestartWithDeliveryAsync(cancellationToken);
        var (target, version) = await ArrangeDeliveredUserAsync(cancellationToken);
        var counts = await StoredEffectsAsync(cancellationToken);
        _authority.CanRun = true;

        // Act
        using var pending = await SendAsync(
            HttpMethod.Patch,
            target,
            new AsyncSend(DeferredRename)
            {
                Async = true,
                Condition = version,
            },
            cancellationToken);

        var completion = await CompletionAsync(pending, cancellationToken);
        using var read = await SendAsync(HttpMethod.Get, target, cancellationToken);
        using var stored = JsonDocument.Parse(await read.Content.ReadAsByteArrayAsync(cancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, pending.StatusCode);
        Assert.Equal(
            "200",
            completion
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "Deferred",
            stored
                .RootElement
                .GetProperty("displayName")
                .GetString());

        Assert.Equal((counts.Journal + 1, counts.Outbox + 1), await StoredEffectsAsync(cancellationToken));
    }

    private async Task RestartWithDeliveryAsync(
        CancellationToken cancellationToken
    )
    {
        Client.Dispose();
        await App.StopAsync(cancellationToken);
        await App.DisposeAsync();
        await StartAsync(
            new AsyncHostOptions
            {
                Configure = builder => builder.Services.AddScoped<IScimResourceMapping<Host>>(_
                    => new ScimDeliveryMapping<Host>(
                        new ScimDeliveryProfile(
                            "tenant",
                            "source",
                            "downstream",
                            "identity",
                            1,
                            ScimIdentityResourceTypes.User,
                            [
                                new ScimFilterPath(null, "userName", null),
                                new ScimFilterPath(null, "displayName", null),
                            ]))),
            },
            cancellationToken);
    }

    private async Task<(string Target, string Version)> ArrangeDeliveredUserAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"deferred-condition"}""",
            cancellationToken);

        if (created.StatusCode != HttpStatusCode.Created
            || await StoredEffectsAsync(cancellationToken) != (1, 1))
        {
            throw new InvalidOperationException("The arranged user was not created with one journal and delivery row.");
        }

        return ("Users/"
            + Assert
                .IsType<Uri>(created.Headers.Location, exactMatch: false)
                .Segments
                .Last(), Assert
                .IsType<EntityTagHeaderValue>(created.Headers.ETag, exactMatch: false)
                .ToString());
    }

    private async Task<JsonElement> CompletionAsync(
        HttpResponseMessage pending,
        CancellationToken cancellationToken
    )
    {
        var claims = await ScimSetCodec.VerifyAsync(
            await ResultAsync(
                "AsyncResults/"
                + pending
                    .Headers
                    .GetValues("Set-Txn")
                    .Single(),
                cancellationToken),
            Authority.Issuer,
            Authority.Audience,
            _authority.Key);

        return claims
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse);
    }

    private async Task<(int Journal, int Outbox)> StoredEffectsAsync(
        CancellationToken cancellationToken
    )
    {
        await using var scope = App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<Host>();
        var journal = await db
            .Set<ScimJournalEntry>()
            .CountAsync(cancellationToken);

        var outbox = await db
            .Set<ScimDeliveryMessage>()
            .CountAsync(cancellationToken);

        return (journal, outbox);
    }
}
