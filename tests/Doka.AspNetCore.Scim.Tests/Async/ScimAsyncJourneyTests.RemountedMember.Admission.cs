namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    [Theory]
    [InlineData(false, HttpStatusCode.Created)]
    [InlineData(true, HttpStatusCode.OK)]
    public async Task PostSite_MemberTargetIncompatibleAtAdmission_CompletesSynchronouslyWithoutATransaction(
        bool bulk,
        HttpStatusCode status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var body = await ArrangeIncompatibleSiteTargetAsync(bulk, cancellationToken);

        // Act
        using var result = await SendIncompatibleSiteAsync(bulk, body, cancellationToken);

        // Assert
        Assert.Equal(status, result.StatusCode);
        Assert.False(result.Headers.Contains("Set-Txn"));
    }

    [Fact]
    public async Task PostBulk_SiteWithAMemberTargetIncompatibleAtAdmission_CreatesThePart()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var body = await ArrangeIncompatibleSiteTargetAsync(true, cancellationToken);

        // Act
        using var result = await SendIncompatibleSiteAsync(true, body, cancellationToken);

        // Assert
        Assert.Equal("201", PartStatus(BulkParts(await ReadAsync(result, cancellationToken))[0]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostSite_MemberTargetIncompatibleAtAdmission_StoresNoAsyncOperationAndJournalsTheSite(
        bool bulk
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var body = await ArrangeIncompatibleSiteTargetAsync(bulk, cancellationToken);

        // Act
        using var result = await SendIncompatibleSiteAsync(bulk, body, cancellationToken);

        // Assert
        await using var lifetime = App.Services.CreateAsyncScope();
        var db = lifetime.ServiceProvider.GetRequiredService<Host>();
        Assert.False(
            await db
                .Set<ScimAsyncOperation>()
                .AnyAsync(cancellationToken));

        Assert.Equal(
            1,
            await db
                .Set<ScimJournalEntry>()
                .CountAsync(row => row.ResourceType == "Site", cancellationToken));
    }

    /// <summary>
    /// Creates a nested team, remounts the site member targets elsewhere, and returns the site request body.
    /// </summary>
    private async Task<string> ArrangeIncompatibleSiteTargetAsync(
        bool bulk,
        CancellationToken cancellationToken
    )
    {
        var memberId = await CreateNestedTeamAsync(cancellationToken);
        _authority.SiteTargets = RemountedSiteTargets();
        var site = new
        {
            schemas = new[] { GroupCoreSchema },
            displayName = "Office",
            members = new[] { NestedTeamMember(memberId) },
        };

        return bulk
            ? JsonSerializer.Serialize(
                new
                {
                    schemas = s_bulkRequestSchemas,
                    Operations = new[]
                    {
                        new
                        {
                            method = "POST",
                            path = "/Sites",
                            bulkId = "office",
                            data = site,
                        },
                    },
                })
            : JsonSerializer.Serialize(site);
    }

    private Task<HttpResponseMessage> SendIncompatibleSiteAsync(
        bool bulk,
        string body,
        CancellationToken cancellationToken
    ) => SendAsync(
        HttpMethod.Post,
        bulk
            ? "/membership-worker/Bulk"
            : "/membership-worker/Sites",
        new AsyncSend(body) { Async = true },
        cancellationToken);
}
