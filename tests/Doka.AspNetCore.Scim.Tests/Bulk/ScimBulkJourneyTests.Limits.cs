using System.IO;
using System.IO.Compression;

namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    [Theory]
    [InlineData(3, 768, 2, 768)]
    [InlineData(1, 2048, 1, 1024)]
    public async Task GetServiceProviderConfig_HostAndBindingBulkLimits_PublishesTheLowerOfEach(
        int operations,
        int bytes,
        int effectiveCount,
        int effectiveBytes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.Capabilities = BulkLimits(operations, bytes);

        // Act
        using var document = await host.GetJsonAsync("ServiceProviderConfig", cancellationToken);
        var bulk = document.RootElement.GetProperty("bulk");

        // Assert
        Assert.Equal(
            effectiveCount,
            bulk
                .GetProperty("maxOperations")
                .GetInt32());

        Assert.Equal(
            effectiveBytes,
            bulk
                .GetProperty("maxPayloadSize")
                .GetInt32());
    }

    [Theory]
    [InlineData(3, 768, 2, 768)]
    [InlineData(1, 2048, 1, 1024)]
    public async Task PostBulk_OneOperationOverThePublishedCount_Returns413WithoutWriting(
        int operations,
        int bytes,
        int effectiveCount,
        int effectiveBytes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.Capabilities = BulkLimits(operations, bytes);
        await host.ArrangeGetAsync("ServiceProviderConfig", cancellationToken);
        var overCount = Creates(effectiveCount + 1);

        // Act
        using var reply = await host.PostEnvelopeAsync("Bulk", overCount, cancellationToken);
        var anyUsers = await host.AnyAsync<ScimUser>(cancellationToken);
        var anyJournal = await host.AnyAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.True(Encoding.UTF8.GetByteCount(overCount) <= effectiveBytes);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, reply.Status);
        Assert.Equal("413", Text(reply.Root, "status"));
        Assert.Contains($"{effectiveCount} operations", Text(reply.Root, "detail"));
        Assert.False(anyUsers);
        Assert.False(anyJournal);
    }

    [Theory]
    [InlineData(3, 768, 2, 768)]
    [InlineData(1, 2048, 1, 1024)]
    public async Task PostBulk_OneByteOverThePublishedSize_Returns413WithoutWriting(
        int operations,
        int bytes,
        int effectiveCount,
        int effectiveBytes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.Capabilities = BulkLimits(operations, bytes);
        await host.ArrangeGetAsync("ServiceProviderConfig", cancellationToken);
        await ArrangeOverCountRefusalAsync(host, effectiveCount, cancellationToken);
        var boundary = Creates(effectiveCount)
            .PadRight(effectiveBytes);

        // Act
        using var reply = await host.PostEnvelopeAsync("Bulk", boundary + " ", cancellationToken);
        var anyUsers = await host.AnyAsync<ScimUser>(cancellationToken);
        var anyJournal = await host.AnyAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(effectiveBytes, Encoding.UTF8.GetByteCount(boundary));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, reply.Status);
        Assert.Equal("413", Text(reply.Root, "status"));
        Assert.Contains($"{effectiveBytes} bytes", Text(reply.Root, "detail"));
        Assert.False(anyUsers);
        Assert.False(anyJournal);
    }

    [Theory]
    [InlineData(3, 768, 2, 768)]
    [InlineData(1, 2048, 1, 1024)]
    public async Task PostBulk_AtThePublishedCountAndSize_CreatesEveryUser(
        int operations,
        int bytes,
        int effectiveCount,
        int effectiveBytes
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.Capabilities = BulkLimits(operations, bytes);
        await host.ArrangeGetAsync("ServiceProviderConfig", cancellationToken);
        await ArrangeOverCountRefusalAsync(host, effectiveCount, cancellationToken);
        var boundary = Creates(effectiveCount)
            .PadRight(effectiveBytes);

        using (var overSize = new StringContent(boundary + " ", Encoding.UTF8, "application/scim+json"))
        {
            await host.ArrangeRefusalAsync("Bulk", overSize, HttpStatusCode.RequestEntityTooLarge, cancellationToken);
        }

        // Act
        using var reply = await host.PostEnvelopeAsync("Bulk", boundary, cancellationToken);
        var users = await host.CountAsync<ScimUser>(cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.All(reply.Operations.EnumerateArray(), op => Assert.Equal("201", Text(op, "status")));
        Assert.Equal(effectiveCount, users);
        Assert.Equal(effectiveCount, journal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task GetServiceProviderConfig_LimitAtTheIntermediateDecodingStage_PublishesTheLimit(
        int excess
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var (_, intermediate, _) = await EncodeGzipThenBrotliAsync(cancellationToken);
        var limit = checked(intermediate - excess);
        host.Isolation.Capabilities = BulkLimits(2, limit);

        // Act
        using var discovery = await host.GetJsonAsync("ServiceProviderConfig", cancellationToken);

        // Assert
        Assert.Equal(
            limit,
            discovery
                .RootElement
                .GetProperty("bulk")
                .GetProperty("maxPayloadSize")
                .GetInt32());
    }

    [Fact]
    public async Task PostBulk_IntermediateDecodingStageAtThePublishedLimit_CreatesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var (wire, limit, plain) = await EncodeGzipThenBrotliAsync(cancellationToken);
        host.Isolation.Capabilities = BulkLimits(2, limit);
        await host.ArrangeGetAsync("ServiceProviderConfig", cancellationToken);
        using var content = new ByteArrayContent(wire);
        content.Headers.ContentEncoding.Add("gzip");
        content.Headers.ContentEncoding.Add("br");

        // Act
        using var reply = await host.PostContentAsync("Bulk", content, cancellationToken);
        var users = await host.CountAsync<ScimUser>(cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.True(wire.Length < limit && plain < limit);
        Assert.Equal(200, (int)reply.Status);
        Assert.Equal("201", Text(reply.Operations[0], "status"));
        Assert.Equal(1, users);
        Assert.Equal(1, journal);
    }

    [Fact]
    public async Task PostBulk_IntermediateDecodingStageOverThePublishedLimit_Returns413WithoutWriting()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        var (wire, intermediate, plain) = await EncodeGzipThenBrotliAsync(cancellationToken);
        var limit = checked(intermediate - 1);
        host.Isolation.Capabilities = BulkLimits(2, limit);
        await host.ArrangeGetAsync("ServiceProviderConfig", cancellationToken);
        using var content = new ByteArrayContent(wire);
        content.Headers.ContentEncoding.Add("gzip");
        content.Headers.ContentEncoding.Add("br");

        // Act
        using var reply = await host.PostContentAsync("Bulk", content, cancellationToken);
        var users = await host.CountAsync<ScimUser>(cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.True(wire.Length < limit && plain < limit);
        Assert.Equal(413, (int)reply.Status);
        Assert.Equal("413", Text(reply.Root, "status"));
        Assert.Equal(0, users);
        Assert.Equal(0, journal);
    }

    [Fact]
    public async Task PostBulk_SmallGzipBodyOverTheDecodedLimit_Returns413NamingTheLimit()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        using var buffer = new MemoryStream();
        await using (var encoder = new GZipStream(buffer, CompressionMode.Compress, leaveOpen: true))
        {
            await encoder.WriteAsync(Encoding.UTF8.GetBytes(new string(' ', 1025)), cancellationToken);
        }

        using var content = new ByteArrayContent(buffer.ToArray());
        content.Headers.ContentEncoding.Add("gzip");

        // Act
        using var response = await host.Client.PostAsync("Bulk", content, cancellationToken);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Contains("1024", body);
    }

    private static ScimServiceCapabilities BulkLimits(
        int operations,
        int bytes
    ) => new(
        [new ScimAuthenticationScheme("oauthbearertoken", "Bearer", "Test bearer")],
        bulkMaxOperations: operations,
        bulkMaxPayloadSize: bytes);

    private static string Creates(
        int count
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = s_bulkSchemas,
            Operations = Enumerable
                .Range(0, count)
                .Select(i => new
                {
                    method = "POST",
                    path = "/Users",
                    bulkId = "new-" + i,
                    data = new
                    {
                        schemas = new[] { ScimIdentitySchemas.User.Id },
                        userName = "bulk-" + i,
                    },
                }),
        });

    private static async Task ArrangeOverCountRefusalAsync(
        BulkHost host,
        int effectiveCount,
        CancellationToken cancellationToken
    )
    {
        using var content = new StringContent(Creates(effectiveCount + 1), Encoding.UTF8, "application/scim+json");
        await host.ArrangeRefusalAsync("Bulk", content, HttpStatusCode.RequestEntityTooLarge, cancellationToken);
    }

    private static async Task<(byte[] Wire, int Intermediate, int Plain)> EncodeGzipThenBrotliAsync(
        CancellationToken cancellationToken
    )
    {
        var body = Encoding.UTF8.GetBytes(SingleCreateRequest.PadRight(800));
        using var inner = new MemoryStream();
        await using (var encoder = new GZipStream(inner, CompressionLevel.NoCompression, leaveOpen: true))
        {
            await encoder.WriteAsync(body, cancellationToken);
        }

        using var wire = new MemoryStream();
        await using (var encoder = new BrotliStream(wire, CompressionLevel.Optimal, leaveOpen: true))
        {
            inner.Position = 0;
            await inner.CopyToAsync(encoder, cancellationToken);
        }

        return (wire.ToArray(), checked((int)inner.Length), body.Length);
    }
}
