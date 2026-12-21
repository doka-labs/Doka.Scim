using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    private const string DeniedAttributeDetail = "Attribute access denied.";

    // WHY: A field the caller may still read is judged by the change check of the write, which reports a refused
    // change rather than a refused access.
    private const string DeniedWriteDetail = "Attribute write denied.";
    private const string RevokedDetail = "Authorization for the original operation was revoked.";

    private const string SelectorRetag = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
         "Operations":[{"op":"replace","path":"urn:example:site:tags:tags[value eq \"old\"]","value":"new"}]}
        """;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PatchSite_DeferredSelector_AppliesItAsOneJournalAndDeliveryRow(
        bool bulk
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, before) = await ArrangeTaggedSiteAsync(cancellationToken);
        var counts = await StoredEffectsAsync(cancellationToken);

        // Act
        using var pending = await QueueSelectorRetagAsync(target, bulk, cancellationToken);
        _authority.CanRun = true;
        var completion = await SelectorCompletionAsync(pending, bulk, cancellationToken);
        var after = await ReadSiteAsync(target, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, pending.StatusCode);
        Assert.Equal(
            "200",
            completion
                .GetProperty("status")
                .GetString());

        Assert.Equal("""["new","keep"]""", after.Tags);
        Assert.NotEqual(before.Version, after.Version);
        Assert.Equal((counts.Journal + 1, counts.Outbox + 1), await StoredEffectsAsync(cancellationToken));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task PatchSite_RightToTheSelectedAttributeWithdrawnAfterAcceptance_CompletesWith403AndStoresNothing(
        bool bulk,
        bool readRight
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, before) = await ArrangeTaggedSiteAsync(cancellationToken);
        var counts = await StoredEffectsAsync(cancellationToken);
        using var pending = await QueueSelectorRetagAsync(target, bulk, cancellationToken);
        if (readRight)
        {
            _authority.DeniedPatchReadField = "tags";
        }
        else
        {
            _authority.DeniedWriteField = "tags";
        }

        // Act
        _authority.CanRun = true;
        var completion = await SelectorCompletionAsync(pending, bulk, cancellationToken);
        _authority.DeniedPatchReadField = null;
        var after = await ReadSiteAsync(target, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, pending.StatusCode);
        AssertFailedCompletion(
            completion,
            "403",
            readRight
                ? DeniedAttributeDetail
                : DeniedWriteDetail);

        Assert.Equal(before, after);
        Assert.Equal(counts, await StoredEffectsAsync(cancellationToken));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PatchSite_WholeGrantOfTheCallerWithdrawnAfterAcceptance_CompletesWith403AndStoresNothing(
        bool bulk
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (target, before) = await ArrangeTaggedSiteAsync(cancellationToken);
        var counts = await StoredEffectsAsync(cancellationToken);
        using var pending = await QueueSelectorRetagAsync(target, bulk, cancellationToken);

        // Act
        _authority.PermanentDenial = true;
        var completion = await SelectorCompletionAsync(pending, bulk, cancellationToken);
        var after = await ReadSiteAsync(target, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Accepted, pending.StatusCode);
        AssertFailedCompletion(completion, "403", RevokedDetail);
        Assert.Equal(before, after);
        Assert.Equal(counts, await StoredEffectsAsync(cancellationToken));
    }

    private static void AssertFailedCompletion(
        JsonElement completion,
        string status,
        string detail
    )
    {
        var error = completion.GetProperty("response");
        Assert.Equal(
            status,
            completion
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            status,
            error
                .GetProperty("status")
                .GetString());

        Assert.False(error.TryGetProperty("scimType", out _));
        Assert.Equal(
            detail,
            error
                .GetProperty("detail")
                .GetString());
    }

    private async Task<(string Target, (string Tags, string? Version) Stored)> ArrangeTaggedSiteAsync(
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
                            "sites",
                            1,
                            s_workerSite,
                            [new ScimFilterPath(null, "displayName", null)]))),
            },
            cancellationToken);

        using var created = await SendAsync(
            HttpMethod.Post,
            "/membership-worker/Sites",
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group","urn:example:site:tags"],
             "displayName":"Office","urn:example:site:tags":{"tags":["old","keep"]}}
            """,
            cancellationToken);

        if (created.StatusCode != HttpStatusCode.Created)
        {
            throw new InvalidOperationException("The arranged site was not created.");
        }

        var target = "/Sites/"
            + Assert
                .IsType<Uri>(created.Headers.Location, exactMatch: false)
                .Segments
                .Last();

        return (target, await ReadSiteAsync(target, cancellationToken));
    }

    private async Task<HttpResponseMessage> QueueSelectorRetagAsync(
        string target,
        bool bulk,
        CancellationToken cancellationToken
    ) => bulk
        ? await SendAsync(
            HttpMethod.Post,
            "/membership-worker/Bulk",
            new AsyncSend(
                $$$"""
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],
                 "Operations":[{"method":"PATCH","path":"{{{target}}}","data":{{{SelectorRetag}}}}]}
                """) { Async = true },
            cancellationToken)
        : await SendAsync(
            HttpMethod.Patch,
            "/membership-worker" + target,
            new AsyncSend(SelectorRetag) { Async = true },
            cancellationToken);

    private async Task<JsonElement> SelectorCompletionAsync(
        HttpResponseMessage pending,
        bool bulk,
        CancellationToken cancellationToken
    )
    {
        var transaction = pending
            .Headers
            .GetValues("Set-Txn")
            .Single();

        var claims = await ScimSetCodec.VerifyAsync(
            await ResultAsync(
                "AsyncResults/"
                + transaction
                + (bulk
                    ? "/0"
                    : string.Empty),
                cancellationToken),
            Authority.Issuer,
            Authority.Audience,
            _authority.Key);

        return claims
            .GetProperty("events")
            .GetProperty(ScimEventUris.AsyncResponse);
    }

    private async Task<(string Tags, string? Version)> ReadSiteAsync(
        string target,
        CancellationToken cancellationToken
    )
    {
        using var read = await SendAsync(HttpMethod.Get, "/membership-worker" + target, cancellationToken);
        using var stored = JsonDocument.Parse(await read.Content.ReadAsByteArrayAsync(cancellationToken));
        var tags = stored
            .RootElement
            .GetProperty("urn:example:site:tags")
            .GetProperty("tags")
            .GetRawText();

        return (tags, read.Headers.ETag?.ToString());
    }
}
