namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed partial class ScimSearchHttpTests
{
    private const string LimitedPath = "Users?count=3&sortBy=userName&attributes=userName,displayName";

    [Theory]
    [InlineData("&startIndex=1")]
    [InlineData("&cursor=")]
    public async Task List_ByteTargetOfTheWholePage_ReturnsEveryRow(
        string start
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var size = await ArrangeEscapedRowsAsync(start, cancellationToken);
        App.Services.GetRequiredService<FixturePolicies>()
            .PageByteTarget = size;

        // Act
        using var response = await SendAsync(LimitedPath + start, "all", cancellationToken);

        // Assert
        Assert.Equal(size, response.Content.Headers.ContentLength);
        Assert.Equal(["aa", "bb", "cc"], UserNames(await BodyAsync(response, cancellationToken)));
    }

    [Theory]
    [InlineData("&startIndex=1")]
    [InlineData("&cursor=")]
    public async Task List_ByteTargetOneByteBelowTheWholePage_LeavesTheLastRowToTheNextPage(
        string start
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var size = await ArrangeEscapedRowsAsync(start, cancellationToken);
        App.Services.GetRequiredService<FixturePolicies>()
            .PageByteTarget = size - 1;

        // Act
        var first = await PageAsync(LimitedPath + start, "all", cancellationToken);
        var next = await PageAsync(
            LimitedPath
            + (first.ContainsKey("nextCursor")
                ? "&cursor=" + CursorOf(first, "nextCursor")
                : "&startIndex=3"),
            "all",
            cancellationToken);

        // Assert
        Assert.Equal(["aa", "bb"], UserNames(first));
        Assert.Equal(["cc"], UserNames(next));
    }

    [Theory]
    [InlineData(0, "aa,bb")]
    [InlineData(1, "bb")]
    public async Task List_ByteTargetOfAPreviousPage_KeepsTheRowsNextToTheCursor(
        int missingBytes,
        string expected
    )
    {
        // Arrange
        // WHY: A cursor holds its expiry, whose text drops trailing zeros. A fixed clock gives the measured page and
        // the page under test the same size.
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new CursorClock { Now = DateTimeOffset.UnixEpoch.AddTicks(1234567) };
        await using var host = new ScimSearchHttpTests();
        await host.StartAsync(new SearchHostOptions { Clock = clock }, cancellationToken);
        var size = await host.ArrangeEscapedRowsAsync("&cursor=", cancellationToken);
        var (_, whole) = await host.PreviousPageAsync(size - 1, cancellationToken);

        // Act
        var (previous, _) = await host.PreviousPageAsync(whole - missingBytes, cancellationToken);

        // Assert
        Assert.Equal(expected.Split(','), previous);
    }

    /// <summary>
    /// Walks to the last row under one byte target, which every cursor keeps, and returns the user names and the size
    /// of the page before it.
    /// </summary>
    private async Task<(string?[] Names, int Size)> PreviousPageAsync(
        int target,
        CancellationToken cancellationToken
    )
    {
        App.Services.GetRequiredService<FixturePolicies>()
            .PageByteTarget = target;

        var last = await PageAsync(LimitedPath + "&cursor=", "all", cancellationToken);
        while (last.ContainsKey("nextCursor"))
        {
            last = await PageAsync(LimitedPath + "&cursor=" + CursorOf(last, "nextCursor"), "all", cancellationToken);
        }

        Assert.Equal(["cc"], UserNames(last));
        using var response = await SendAsync(
            LimitedPath + "&cursor=" + CursorOf(last, "previousCursor"),
            "all",
            cancellationToken);

        var size = response.Content.Headers.ContentLength
            ?? throw new InvalidOperationException("The page has no length.");

        return (UserNames(await BodyAsync(response, cancellationToken))
            .ToArray(), checked((int)size));
    }

    /// <summary>
    /// Creates three users whose names JSON writes with escapes and returns the size of the page that holds them all.
    /// </summary>
    /// <remarks>
    /// The last row is larger than the others by more than two cursors differ in length, so a target near the size of
    /// the first two rows never admits the last two.
    /// </remarks>
    private async Task<int> ArrangeEscapedRowsAsync(
        string start,
        CancellationToken cancellationToken
    )
    {
        foreach (var (name, repetitions) in new[] { ("aa", 500), ("bb", 500), ("cc", 600) })
        {
            using var created = await SendAsync(
                "Users",
                "all",
                new JsonObject
                {
                    ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id),
                    ["userName"] = name,
                    ["displayName"] = string.Concat(Enumerable.Repeat("\u00e9<\ud83d\ude00\"\\", repetitions)),
                },
                cancellationToken);

            created.EnsureSuccessStatusCode();
        }

        using var page = await SendAsync(LimitedPath + start, "all", cancellationToken);
        page.EnsureSuccessStatusCode();

        return checked((int)(page.Content.Headers.ContentLength
            ?? throw new InvalidOperationException("The page has no length.")));
    }
}
