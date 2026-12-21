using System.Text.Json.Serialization;

namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed partial class ScimSearchHttpTests
{
    private const string WriteAsStringQuery = "Users?sortBy=userName&count=1&";
    private const int OversizedPageTarget = 32 * 1024;

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "1")]
    public async Task List_FirstPageWithHostWriteAsString_KeepsNumericPaginationAndTheWireLength(
        bool cursor,
        string? startIndex
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWriteAsStringHostAsync(cancellationToken);
        var selector = cursor
            ? "cursor="
            : "startIndex=1";

        // Act
        var page = await host.ReadWriteAsStringPageAsync(selector, cancellationToken);

        // Assert
        AssertWriteAsStringPage(page, startIndex, "anna");
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(false, "2")]
    public async Task List_LastPageWithHostWriteAsString_KeepsNumericPaginationAndOmitsTheNextCursor(
        bool cursor,
        string? startIndex
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartWriteAsStringHostAsync(cancellationToken);
        var continuation = "startIndex=2";
        if (cursor)
        {
            var first = await host.ReadWriteAsStringPageAsync("cursor=", cancellationToken);
            using var firstDocument = JsonDocument.Parse(first.Bytes);
            continuation = "cursor="
                + Uri.EscapeDataString(
                    Assert.IsType<string>(
                        firstDocument
                            .RootElement
                            .GetProperty("nextCursor")
                            .GetString(),
                        exactMatch: false));
        }

        // Act
        var page = await host.ReadWriteAsStringPageAsync(continuation, cancellationToken);

        // Assert
        AssertWriteAsStringPage(page, startIndex, "bert");
        using var last = JsonDocument.Parse(page.Bytes);
        Assert.False(last.RootElement.TryGetProperty("nextCursor", out _));
    }

    [Fact]
    public async Task List_OversizedFirstResource_TravelsAloneWithoutHostConverters()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var counter = new HostEncodingCounter();
        await using var host = await StartOversizedResourceHostAsync(counter, cancellationToken);
        counter.Reset();

        // Act
        using var first = await host.SendAsync("Users?sortBy=userName", "all", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.True(first.Content.Headers.ContentLength > OversizedPageTarget);
        var page = await BodyAsync(first, cancellationToken);
        Assert.Equal(
            "alice",
            (string?)Assert
                .IsType<JsonNode>(
                    Assert.Single(
                        Assert
                            .IsType<JsonNode>(page["Resources"], exactMatch: false)
                            .AsArray()),
                    exactMatch: false)["userName"]);

        Assert.Equal(
            new string('a', 64 * 1024),
            (string?)Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(page["Resources"], exactMatch: false)[0],
                    exactMatch: false)["displayName"]);

        Assert.Equal(0, counter.Count);
    }

    [Fact]
    public async Task List_CursorAfterAnOversizedResource_ContinuesWithoutHostConverters()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var counter = new HostEncodingCounter();
        await using var host = await StartOversizedResourceHostAsync(counter, cancellationToken);
        using var first = await host.SendAsync("Users?sortBy=userName", "all", cancellationToken);
        var nextCursor = Assert
            .IsType<JsonNode>((await BodyAsync(first, cancellationToken))["nextCursor"], exactMatch: false)
            .GetValue<string>();

        counter.Reset();

        // Act
        using var next = await host.SendAsync("Users?sortBy=userName&cursor=" + nextCursor, "all", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, next.StatusCode);
        Assert.InRange(Assert.NotNull(next.Content.Headers.ContentLength), 1, OversizedPageTarget);
        var page = await BodyAsync(next, cancellationToken);
        Assert.Equal(
            "bob",
            (string?)Assert
                .IsType<JsonNode>(
                    Assert.Single(
                        Assert
                            .IsType<JsonNode>(page["Resources"], exactMatch: false)
                            .AsArray()),
                    exactMatch: false)["userName"]);

        Assert.False(page.ContainsKey("nextCursor"));
        Assert.Equal(0, counter.Count);
    }

    private static async Task<ScimSearchHttpTests> StartWriteAsStringHostAsync(
        CancellationToken cancellationToken
    )
    {
        var host = new ScimSearchHttpTests();
        await host.StartAsync(
            new SearchHostOptions
            {
                ConfigureServices = services => services.ConfigureHttpJsonOptions(options
                    => options.SerializerOptions.NumberHandling = JsonNumberHandling.WriteAsString),
            },
            cancellationToken);

        await host.CreateAsync("anna", cancellationToken);
        await host.CreateAsync("bert", cancellationToken);

        return host;
    }

    private async Task<WireListPage> ReadWriteAsStringPageAsync(
        string selector,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            new Uri(WriteAsStringQuery + selector, UriKind.Relative));

        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "all");
        using var response = await Client.SendAsync(
            request,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        var declared = response.Content.Headers.ContentLength;
        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);

        return new WireListPage(response.StatusCode, declared, bytes);
    }

    private static void AssertWriteAsStringPage(
        WireListPage page,
        string? startIndex,
        string expectedName
    )
    {
        Assert.Equal(HttpStatusCode.OK, page.Status);
        Assert.NotNull(page.DeclaredLength);
        Assert.Equal(page.Bytes.LongLength, page.DeclaredLength.Value);
        using var document = JsonDocument.Parse(page.Bytes);
        AssertNumber(document.RootElement, "totalResults", 2);
        AssertNumber(document.RootElement, "itemsPerPage", 1);

        // WHY: The raw text tells a JSON number from the string that the host writer would otherwise produce.
        Assert.Equal(
            startIndex,
            document.RootElement.TryGetProperty("startIndex", out var index)
                ? index.GetRawText()
                : null);

        Assert.Equal(
            expectedName,
            Assert
                .Single(
                    document
                        .RootElement
                        .GetProperty("Resources")
                        .EnumerateArray())
                .GetProperty("userName")
                .GetString());

        static void AssertNumber(
            JsonElement page,
            string name,
            int expected
        )
        {
            var number = page.GetProperty(name);
            Assert.Equal(JsonValueKind.Number, number.ValueKind);
            Assert.Equal(expected, number.GetInt32());
        }
    }

    private static async Task<ScimSearchHttpTests> StartOversizedResourceHostAsync(
        HostEncodingCounter counter,
        CancellationToken cancellationToken
    )
    {
        var host = new ScimSearchHttpTests();
        await host.StartAsync(
            new SearchHostOptions
            {
                ConfigureServices = services
                    => services.ConfigureHttpJsonOptions(options
                        => options.SerializerOptions.Converters.Add(counter)),
            },
            cancellationToken);

        host.App.Services.GetRequiredService<FixturePolicies>()
            .PageByteTarget = OversizedPageTarget;

        using var created = await host.SendAsync(
            "Users",
            "all",
            new JsonObject
            {
                ["schemas"] = new JsonArray(ScimIdentitySchemas.User.Id),
                ["userName"] = "alice",
                ["displayName"] = new string('a', 64 * 1024),
            },
            cancellationToken);

        RequireStatus(created, HttpStatusCode.Created);
        await host.CreateAsync("bob", cancellationToken);

        return host;
    }

    private sealed record WireListPage(
        HttpStatusCode Status,
        long? DeclaredLength,
        byte[] Bytes
    );

    private sealed class HostEncodingCounter : JsonConverter<JsonObject>
    {
        private int _count;
        internal int Count => Volatile.Read(ref _count);
        internal void Reset() => Interlocked.Exchange(ref _count, 0);

        public override JsonObject Read(
            ref Utf8JsonReader reader,
            Type typeToConvert,
            JsonSerializerOptions options
        ) => Assert
            .IsType<JsonNode>(JsonNode.Parse(ref reader), exactMatch: false)
            .AsObject();

        public override void Write(
            Utf8JsonWriter writer,
            JsonObject value,
            JsonSerializerOptions options
        )
        {
            Interlocked.Increment(ref _count);
            value.WriteTo(writer, options);
        }
    }
}
