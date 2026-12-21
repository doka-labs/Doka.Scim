using System.IO;
using System.IO.Compression;
using System.Net.Http.Headers;
using Doka.Scim.Protocol.Bulk;

namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private const string SingleCreateRequest = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[{"method":"POST","path":"/Users",
        "bulkId":"a","data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"one"}}]}
        """;

    [Fact]
    public async Task PostBulk_OneUtf8Preamble_CreatesTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        using var content = new ByteArrayContent(PreambledCreate(1));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/scim+json");

        // Act
        using var reply = await host.PostContentAsync("Bulk", content, cancellationToken);
        var users = await host.CountAsync<ScimUser>(cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.Equal("201", Text(reply.Operations[0], "status"));
        Assert.Equal(1, users);
        Assert.Equal(1, journal);
    }

    [Fact]
    public async Task PostBulk_TwoUtf8Preambles_Returns400InvalidSyntaxWithoutWriting()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        using var content = new ByteArrayContent(PreambledCreate(2));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/scim+json");

        // Act
        using var reply = await host.PostContentAsync("Bulk", content, cancellationToken);
        var users = await host.CountAsync<ScimUser>(cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
        Assert.Equal("invalidSyntax", Text(reply.Root, "scimType"));
        Assert.Equal(0, users);
        Assert.Equal(0, journal);
    }

    [Fact]
    public void ParseBulkRequest_OneUtf8Preamble_ReturnsTheRequest()
    {
        // Arrange
        var bytes = PreambledCreate(1);

        // Act
        var request = ScimBulkRequest.Parse(bytes);

        // Assert
        Assert.NotNull(request);
    }

    [Fact]
    public void ParseBulkRequest_TwoUtf8Preambles_ThrowsInvalidSyntax()
    {
        // Arrange
        var bytes = PreambledCreate(2);

        // Act
        var exception = Record.Exception(() => ScimBulkRequest.Parse(bytes));

        // Assert
        var refused = Assert.IsType<ScimProtocolException>(exception);
        Assert.Equal("invalidSyntax", refused.ScimType);
    }

    [Theory]
    [InlineData("gzip")]
    [InlineData("X-GZip")]
    [InlineData("deflate")]
    [InlineData("br")]
    public async Task PostBulk_TruncatedCompressedBody_Returns400WithoutWriting(
        string coding
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        using var buffer = new MemoryStream();
        await using (var encoder = Encoder(coding, buffer))
        {
            await encoder.WriteAsync(
                Encoding.UTF8.GetBytes(SingleCreateRequest + new string(' ', 10)),
                cancellationToken);
        }

        using var content = new ByteArrayContent(buffer.GetBuffer(), 0, (int)buffer.Length - 1);
        content.Headers.ContentEncoding.Add(coding);

        // Act
        using var response = await host.Client.PostAsync("Bulk", content, cancellationToken);
        var users = await host.CountAsync<ScimUser>(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, users);
    }

    [Theory]
    [InlineData("gzip", false)]
    [InlineData("gzip", true)]
    [InlineData("X-GZip", true)]
    [InlineData("deflate", false)]
    [InlineData("br", false)]
    public async Task PostBulk_CompleteCompressedRepresentation_CreatesTheUser(
        string coding,
        bool concatenated
    )
    {
        // Arrange
        const string first = """{"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],""";
        const string second = """
            "Operations":[{"method":"POST","path":"/Users","bulkId":"a",
            "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"one"}}]}
            """;

        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        using var buffer = new MemoryStream();
        foreach (var part in concatenated
            ? new[] { first, second }
            : new[] { first + second })
        {
            await using var encoder = Encoder(coding, buffer);
            await encoder.WriteAsync(Encoding.UTF8.GetBytes(part), cancellationToken);
        }

        using var content = new ByteArrayContent(buffer.ToArray());
        content.Headers.ContentEncoding.Add(coding);

        // Act
        using var reply = await host.PostContentAsync("Bulk", content, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
        Assert.Equal("201", Text(reply.Operations[0], "status"));
    }

    [Theory]
    [InlineData(4, 408)]
    [InlineData(7, 503)]
    public async Task PostBulk_DeadlineExpiresAtClockReading_ReturnsTheMatchingErrorWithoutWriting(
        int expireAt,
        int expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Clock.ExpireAt = expireAt;
        using var bytes = new MemoryStream();
        await using (var encoder = new BrotliStream(bytes, CompressionMode.Compress, true))
        {
            await encoder.WriteAsync("{}"u8.ToArray(), cancellationToken);
        }

        using var content = new ByteArrayContent(bytes.ToArray());
        content.Headers.ContentEncoding.Add("br");

        // Act
        using var reply = await host.PostContentAsync("Bulk", content, cancellationToken);
        var records = await host.CountAsync<ScimResourceRecord>(cancellationToken);

        // Assert
        Assert.Equal(expected, (int)reply.Status);
        Assert.False(reply.Root.TryGetProperty("scimType", out _));
        Assert.Equal(0, records);
    }

    private static byte[] PreambledCreate(
        int preambles
    ) => Encoding.UTF8.GetBytes(
        new string((char)0xFEFF, preambles)
        + """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
        {"method":"POST","bulkId":"one","path":"/Users",
        "data":{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"test"}}]}
        """);

    private static Stream Encoder(
        string coding,
        Stream target
    ) => coding switch
    {
        "gzip" or "X-GZip" => new GZipStream(target, CompressionMode.Compress, true),
        "deflate" => new ZLibStream(target, CompressionMode.Compress, true),
        _ => new BrotliStream(target, CompressionMode.Compress, true),
    };
}
