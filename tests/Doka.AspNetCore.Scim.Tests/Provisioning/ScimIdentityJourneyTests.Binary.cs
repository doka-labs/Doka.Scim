namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private static readonly ScimSchemaDefinition s_binaryFields = new(
        "urn:example:binary",
        "BinaryFields",
        [
            new ScimAttributeDefinition("payload", ScimAttributeType.Binary)
            {
                BinaryEncoding = ScimBinaryEncoding.Base64Url,
            },
            new ScimAttributeDefinition("padded", ScimAttributeType.Binary)
            {
                BinaryEncoding = ScimBinaryEncoding.Base64Url,
                RequiresBinaryPadding = true,
            },
            new ScimAttributeDefinition("standard", ScimAttributeType.Binary),
        ]);

    private static readonly ScimResourceTypeDefinition s_binaryAsset = new(
        "BinaryAsset",
        "/BinaryAssets",
        s_binaryFields);

    private static readonly ScimResourceTypeDefinition s_binaryUser = new(
        "User",
        "/Users",
        ScimIdentitySchemas.User,
        [new ScimSchemaExtension(s_binaryFields, false)]);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Post_StandardBase64ForUrlSafeBinary_Returns400(
        bool extension
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var response = await PostBinaryAsync(extension, "invalid", "+/8=", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Post_EquivalentUrlSafeEncodings_PersistTheSameOctets(
        bool extension
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        await SeedBinaryAsync(extension, cancellationToken);

        // Assert
        await using var scope = App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<HostContext>();
        var persisted = await db
            .Set<ScimAttributeRecord>()
            .AsNoTracking()
            .Where(row => row.SchemaId == s_binaryFields.Id && row.AttributePath == "payload")
            .Select(row => row.BinaryValue)
            .ToListAsync(cancellationToken);

        Assert.Equal(3, persisted.Count);
        Assert.Equal(2, persisted.Count(value => value is [0xfb, 0xff]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Get_StoredBinaryAttributes_ReturnsEachConfiguredEncoding(
        bool extension
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (high, _) = await SeedBinaryAsync(extension, cancellationToken);

        // Act
        using var loaded = await SendAsync(
            HttpMethod.Get,
            BinaryCollection(extension) + "/" + high,
            "binary",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, loaded.StatusCode);
        using var current = await ReadAsync(loaded, cancellationToken);
        var fields = extension
            ? current.RootElement.GetProperty(s_binaryFields.Id)
            : current.RootElement;

        Assert.Equal(
            "-_8",
            fields
                .GetProperty("payload")
                .GetString());

        Assert.Equal(
            "-_8=",
            fields
                .GetProperty("padded")
                .GetString());

        Assert.Equal(
            "+/8=",
            fields
                .GetProperty("standard")
                .GetString());
    }

    [Theory]
    [InlineData(true, "eq", "-_8", 2)]
    [InlineData(true, "eq", "-_8=", 2)]
    [InlineData(true, "ne", "-_8", 1)]
    [InlineData(true, "sw", "-w", 2)]
    [InlineData(true, "co", "_w", 2)]
    [InlineData(true, "ew", "_w", 2)]
    [InlineData(false, "eq", "-_8", 2)]
    [InlineData(false, "eq", "-_8=", 2)]
    [InlineData(false, "ne", "-_8", 1)]
    [InlineData(false, "sw", "-w", 2)]
    [InlineData(false, "co", "_w", 2)]
    [InlineData(false, "ew", "_w", 2)]
    public async Task Get_FilterOnBinaryPayload_MatchesByOctets(
        bool extension,
        string operation,
        string value,
        int matches
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await SeedBinaryAsync(extension, cancellationToken);

        // Act
        using var response = await FindBinaryAsync(extension, operation, value, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            matches,
            document
                .RootElement
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Theory]
    [InlineData(true, "eq")]
    [InlineData(false, "eq")]
    [InlineData(true, "gt")]
    [InlineData(false, "gt")]
    [InlineData(true, "ge")]
    [InlineData(false, "ge")]
    [InlineData(true, "lt")]
    [InlineData(false, "lt")]
    [InlineData(true, "le")]
    [InlineData(false, "le")]
    public async Task Get_InvalidFilterOnBinaryPayload_Returns400InvalidFilter(
        bool extension,
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var operand = operation == "eq"
            ? "+/8="
            : "-_8=";

        // Act
        using var response = await FindBinaryAsync(extension, operation, operand, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var error = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            "invalidFilter",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Get_SortedByBinaryPayload_ReturnsTheLowestOctetsFirstWithOnlyTheProjection(
        bool extension
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, low) = await SeedBinaryAsync(extension, cancellationToken);
        var encodedPath = Uri.EscapeDataString(BinaryPath(extension));

        // Act
        using var sorted = await SendAsync(
            HttpMethod.Get,
            BinaryCollection(extension) + "?sortBy=" + encodedPath + "&sortOrder=ascending&attributes=" + encodedPath,
            "binary",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, sorted.StatusCode);
        using var page = await ReadAsync(sorted, cancellationToken);
        var first = page
            .RootElement
            .GetProperty("Resources")[0];

        Assert.Equal(
            low,
            first
                .GetProperty("id")
                .GetString());

        var projected = extension
            ? first.GetProperty(s_binaryFields.Id)
            : first;

        Assert.Equal(
            "AA",
            projected
                .GetProperty("payload")
                .GetString());

        Assert.False(projected.TryGetProperty("standard", out _));
    }

    private static string BinaryCollection(
        bool extension
    ) => "/binary"
        + (extension
            ? s_binaryUser
            : s_binaryAsset).Endpoint;

    private static string BinaryPath(
        bool extension
    ) => extension
        ? s_binaryFields.Id + ":payload"
        : "payload";

    private async Task<(string High, string Low)> SeedBinaryAsync(
        bool extension,
        CancellationToken cancellationToken
    )
    {
        var high = await CreateBinaryAsync(extension, "first", "-_8=", cancellationToken);
        await CreateBinaryAsync(extension, "second", "-_8", cancellationToken);
        var low = await CreateBinaryAsync(extension, "third", "AA", cancellationToken);

        return (high, low);
    }

    private async Task<string> CreateBinaryAsync(
        bool extension,
        string name,
        string binary,
        CancellationToken cancellationToken
    )
    {
        using var response = await PostBinaryAsync(extension, name, binary, cancellationToken);
        response.EnsureSuccessStatusCode();
        using var document = await ReadAsync(response, cancellationToken);

        return Assert.IsType<string>(
            document
                .RootElement
                .GetProperty("id")
                .GetString(),
            exactMatch: false);
    }

    private Task<HttpResponseMessage> PostBinaryAsync(
        bool extension,
        string name,
        string binary,
        CancellationToken cancellationToken
    )
    {
        var values = new JsonObject
        {
            ["payload"] = binary,
            ["padded"] = "-_8=",
            ["standard"] = "+/8=",
        };

        var input = extension
            ? new JsonObject
            {
                ["schemas"] = new JsonArray(s_binaryUser.BaseSchema.Id, s_binaryFields.Id),
                ["userName"] = name,
                [s_binaryFields.Id] = values,
            }
            : values;

        if (!extension)
        {
            input["schemas"] = new JsonArray(s_binaryAsset.BaseSchema.Id);
        }

        return SendAsync(
            HttpMethod.Post,
            BinaryCollection(extension),
            "binary",
            input.ToJsonString(),
            cancellationToken);
    }

    private Task<HttpResponseMessage> FindBinaryAsync(
        bool extension,
        string operation,
        string value,
        CancellationToken cancellationToken
    )
    {
        var expression = BinaryPath(extension) + " " + operation + " " + JsonSerializer.Serialize(value);

        return SendAsync(
            HttpMethod.Get,
            BinaryCollection(extension) + "?filter=" + Uri.EscapeDataString(expression),
            "binary",
            cancellationToken);
    }
}
