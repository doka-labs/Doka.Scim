using Microsoft.IdentityModel.JsonWebTokens;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    private const string PollPath = "/Events/account/Poll";

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task PostPoll_DisclosureChangesBeforeTheReply_Returns403WithAScimError(
        int maximum
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        ArrangeDisclosureChangeDuringPoll(host);

        // Act
        using var denied = await host.PostJsonAsync(
            PollPath,
            $$"""{"returnImmediately":true,"maxEvents":{{maximum}}}""",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        await AssertScimErrorAsync(
            denied,
            "403",
            cancellationToken,
            "The poll result is unavailable under the current disclosure policy.");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task PostPoll_DisclosureRestoredAfterARefusedPoll_ReturnsThePendingSet(
        int maximum
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        ArrangeDisclosureChangeDuringPoll(host);
        using (var denied = await host.PostJsonAsync(
            PollPath,
            $$"""{"returnImmediately":true,"maxEvents":{{maximum}}}""",
            cancellationToken))
        {
            Arranged(denied.StatusCode == HttpStatusCode.Forbidden, "the first poll was refused");
        }

        host.Authority.PollGrantCaptured = null;
        host.Authority.DisclosureRevision = null;

        // Act
        using var allowed = await host.PostJsonAsync(PollPath, """{"returnImmediately":true}""", cancellationToken);
        using var body = JsonDocument.Parse(await allowed.Content.ReadAsByteArrayAsync(cancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.False(string.IsNullOrEmpty(Text(body.RootElement.GetProperty("sets"), id)));
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("2.5")]
    [InlineData("\"3\"")]
    public async Task PostPoll_MaxEventsThatIsNoNonNegativeInteger_Returns400(
        string maximum
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await ArrangeOneEventOverTheHostLimitAsync(host, cancellationToken);

        // Act
        using var result = await host.PostJsonAsync(
            PollPath,
            $$"""{"maxEvents":{{maximum}},"returnImmediately":true}""",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, result.StatusCode);
    }

    [Theory]
    [InlineData("2147483648")]
    [InlineData("99999999999999999999999999999999")]
    public async Task PostPoll_MaxEventsAboveTheHostLimit_DeliversOnlyTheHostLimitAndSignalsMore(
        string maximum
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var limit = await ArrangeOneEventOverTheHostLimitAsync(host, cancellationToken);

        // Act
        using var result = await host.PostJsonAsync(
            PollPath,
            $$"""{"maxEvents":{{maximum}},"returnImmediately":true}""",
            cancellationToken);

        using var page = JsonDocument.Parse(await result.Content.ReadAsByteArrayAsync(cancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.OK, result.StatusCode);
        Assert.Equal(
            limit,
            page
                .RootElement
                .GetProperty("sets")
                .EnumerateObject()
                .Count());

        Assert.True(
            page
                .RootElement
                .GetProperty("moreAvailable")
                .GetBoolean());
    }

    [Fact]
    public async Task PostPoll_TwoPendingEvents_ReturnsBothUnderTheirJti()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var first = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        var second = await host.PublishAsync("account", "action", "/Users/2", cancellationToken);

        // Act
        using var delivery = await host.PostJsonAsync(PollPath, """{"returnImmediately":true}""", cancellationToken);
        using var page = JsonDocument.Parse(await delivery.Content.ReadAsByteArrayAsync(cancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.OK, delivery.StatusCode);
        var sets = page
            .RootElement
            .GetProperty("sets")
            .EnumerateObject()
            .ToArray();

        Assert.Equal(
            new[] { first, second }.Order(StringComparer.Ordinal),
            sets
                .Select(set => set.Name)
                .Order(StringComparer.Ordinal));

        Assert.All(sets, set => Assert.Equal(set.Name, new JsonWebToken(set.Value.GetString()).Id));
    }

    [Fact]
    public async Task PostPoll_ReceiptWithAnUnregisteredErrorCode_Returns400AndKeepsEveryDeliveredEventPending()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var first = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        var second = await host.PublishAsync("account", "action", "/Users/2", cancellationToken);
        using (var delivery = await host.PostJsonAsync(PollPath, """{"returnImmediately":true}""", cancellationToken))
        {
            delivery.EnsureSuccessStatusCode();
        }

        var outcomes = JsonSerializer.Serialize(
            new
            {
                ack = new[] { first },
                setErrs = new Dictionary<string, object>
                {
                    [second] = new
                    {
                        err = "invalid-key",
                        description = "Invalid event",
                    },
                },
                returnImmediately = true,
            });

        using var receipt = new StringContent(outcomes, Encoding.UTF8, "application/json");
        receipt.Headers.ContentLanguage.Add("en");

        // Act
        using var response = await host.Client.PostAsync(
            new Uri(PollPath, UriKind.Relative),
            receipt,
            cancellationToken);

        List<ScimSetEvidence?> evidence = [];
        foreach (var id in new[] { first, second })
        {
            evidence.Add(await host.Feeds.EvidenceAsync(host.Actor, "account", false, id, cancellationToken));
        }

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.All(
            evidence,
            entry =>
            {
                Assert.True(
                    Assert.IsType<ScimSetEvidence>(entry, exactMatch: false)
                        .OriginalPresent);

                Assert.Null(entry.Acknowledged);
            });
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(", ,")]
    [InlineData("en_US")]
    [InlineData("de, *")]
    [InlineData("en;q=0.5")]
    [InlineData("\"en\"")]
    public async Task PostPoll_ErrorDescriptionsWithoutAValidContentLanguage_Returns400(
        string? language
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        using var content = ErrorDescriptions(language);

        // Act
        using var response = await host.Client.PostAsync(
            new Uri(PollPath, UriKind.Relative),
            content,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("de-CH, en")]
    [InlineData(", de-CH,, en,")]
    [InlineData("en-a-test")]
    [InlineData("x-team")]
    public async Task PostPoll_ErrorDescriptionsWithAValidContentLanguage_Returns200(
        string language
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        using var content = ErrorDescriptions(language);

        // Act
        using var response = await host.Client.PostAsync(
            new Uri(PollPath, UriKind.Relative),
            content,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static void ArrangeDisclosureChangeDuringPoll(
        SetHost host
    )
    {
        var reads = 0;
        host.Authority.PollGrantCaptured = () =>
        {
            if (++reads == 2)
            {
                host.Authority.DisclosureRevision = "restricted";
            }
        };
    }

    private static async Task<int> ArrangeOneEventOverTheHostLimitAsync(
        SetHost host,
        CancellationToken cancellationToken
    )
    {
        var limit = host.Scoped<ScimSetTransportOptions>()
            .MaximumItems;

        for (var index = 0; index <= limit; index++)
        {
            await host.PublishAsync(
                "account",
                "action",
                "/Users/" + index.ToString(CultureInfo.InvariantCulture),
                cancellationToken);
        }

        return limit;
    }

    private static StringContent ErrorDescriptions(
        string? language
    )
    {
        var content = new StringContent(
            """
            {"setErrs":{"event":{"err":"invalid_request","description":"Invalid."}},"returnImmediately":true}
            """,
            Encoding.UTF8,
            "application/json");

        if (language is not null)
        {
            Arranged(
                content.Headers.TryAddWithoutValidation("Content-Language", language),
                "the Content-Language header was added");
        }

        return content;
    }
}
