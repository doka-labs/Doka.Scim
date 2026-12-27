using System.IO;
using System.IO.Compression;
using Doka.AspNetCore.Scim.Conditions;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Microsoft.AspNetCore.ResponseCompression;

namespace Doka.AspNetCore.Scim.Tests.Conditions;

public sealed class ScimRepresentationTests : IAsyncLifetime
{
    private static readonly ScimProvisioningScope s_scope = new("tenant", "source", "actor");

    private WebApplication App
    {
        get => field ?? throw new InvalidOperationException("InitializeAsync starts the test host first.");
        set;
    }

    private HttpClient Client
    {
        get => field ?? throw new InvalidOperationException("InitializeAsync starts the test host first.");
        set;
    }

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScimTestBudget();
        builder.Services.AddScimTestChallenge();

        // WHY: These tests cover the byte comparison of the HTTP rule; ScimPutValidatorTests covers the default.
        builder.Services.AddSingleton(
            new ScimPutValidatorOptions { Rule = ScimPutValidatorRule.Rfc9110UntransformedOnly });

        builder
            .WebHost
            .UseKestrel()
            .UseUrls("http://127.0.0.1:0");

        builder.Services.AddResponseCompression(options =>
        {
            options.Providers.Add<GzipCompressionProvider>();
            options.MimeTypes = ["application/scim+json"];
        });

        App = builder.Build();
        App.UseResponseCompression();
        App.MapMethods(
            "/resource",
            ["GET", "HEAD", "PUT"],
            async http =>
            {
                var gzip = http.Request.Query.ContainsKey("gzip");
                var projected = new JsonObject
                {
                    ["id"] = "case-Sensitive",
                    ["displayName"] = "Dominic",
                };

                var selected = ScimSelectedRepresentation.Create(projected, 17, s_scope, "codec1", true, gzip);
                var modified = new DateTimeOffset(
                    2020,
                    1,
                    2,
                    3,
                    4,
                    5,
                    TimeSpan.Zero);

                var status = ScimRequestConditions
                    .Parse(http.Request.Headers, TimeProvider.System)
                    .Evaluate(http.Request.Method, true, selected.EntityTag, modified);

                http.Response.Headers.ContentLocation = "/resource";
                if (status.HasValue)
                {
                    http.Response.StatusCode = status.Value;
                    if (status != 304)
                    {
                        return;
                    }
                }

                if (HttpMethods.IsPut(http.Request.Method)
                    && http.Request.Query.ContainsKey("preserved"))
                {
                    using var buffer = new MemoryStream();
                    await http.Request.Body.CopyToAsync(buffer, http.RequestAborted);
                    var received = buffer.ToArray();
                    var stored = http.Request.Query.ContainsKey("transformed")
                        ? [.. received, 32]
                        : received.ToArray();

                    await selected.WritePutAsync(http, received, stored, modified);

                    return;
                }

                await selected.WriteAsync(http, modified);
            });

        await App.StartAsync(TestContext.Current.CancellationToken);
        Client = new HttpClient
        {
            Timeout = Timeout.InfiniteTimeSpan,
            BaseAddress = new Uri(App.Urls.Single()),
        };
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await App.StopAndDisposeAsync();
    }

    [Fact]
    public async Task Get_Resource_EntityTagEqualsMetaVersion()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var get = await GetAsync("/resource", cancellationToken);
        using var body = await BodyAsync(get, cancellationToken);

        // Assert
        Assert.Equal(
            Assert
                .IsType<EntityTagHeaderValue>(get.Headers.ETag, exactMatch: false)
                .ToString(),
            body
                .RootElement
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());
    }

    [Fact]
    public async Task Get_IfNoneMatchWeakFormOfCurrentTag_Returns304WithValidatorHeaders()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var get = await GetAsync("/resource", cancellationToken);
        var tag = Assert
            .IsType<EntityTagHeaderValue>(get.Headers.ETag, exactMatch: false)
            .ToString();

        // Act
        using var unchanged = await SendAsync(HttpMethod.Get, "/resource", null, "W/" + tag, cancellationToken);
        var content = await unchanged.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotModified, unchanged.StatusCode);
        Assert.Empty(content);
        Assert.Equal(get.Headers.ETag, unchanged.Headers.ETag);
        Assert.Equal(get.Headers.CacheControl, unchanged.Headers.CacheControl);
        Assert.Equal(get.Headers.Vary, unchanged.Headers.Vary);
        Assert.Equal(get.Content.Headers.ContentLocation, unchanged.Content.Headers.ContentLocation);
        Assert.NotNull(unchanged.Headers.Date);
        Assert.Empty(unchanged.TrailingHeaders);
    }

    [Fact]
    public async Task Get_Resource_SendsEveryFieldInOneLine()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var get = await GetAsync("/resource", cancellationToken);

        // Assert
        var fields = get
            .Headers
            .NonValidated
            .Concat(get.Content.Headers.NonValidated)
            .ToArray();

        Assert.Contains(fields, field => field.Key == "ETag");
        Assert.All(fields, field => Assert.Single(field.Value));
    }

    [Fact]
    public async Task Put_IfMatchCurrentTag_Returns200WithoutValidatorHeaders()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var get = await GetAsync("/resource", cancellationToken);
        var tag = Assert
            .IsType<EntityTagHeaderValue>(get.Headers.ETag, exactMatch: false)
            .ToString();

        // Act
        using var put = await SendAsync(HttpMethod.Put, "/resource", tag, null, cancellationToken);
        using var result = await BodyAsync(put, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        Assert.Null(put.Headers.ETag);
        Assert.Null(put.Content.Headers.LastModified);
        Assert.Equal(
            tag,
            result
                .RootElement
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());
    }

    [Fact]
    public async Task Get_GzipRepresentation_IsEncodedOnceWithItsOwnEntityTag()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var identity = await GetAsync("/resource", cancellationToken);
        using var gzip = await GetAsync("/resource?gzip", cancellationToken);

        // Assert
        Assert.Empty(identity.Content.Headers.ContentEncoding);
        Assert.Equal(["gzip"], gzip.Content.Headers.ContentEncoding);
        Assert.NotEqual(identity.Headers.ETag, gzip.Headers.ETag);
    }

    [Fact]
    public async Task Get_GzipRepresentationRequestedTwice_ReturnsSameBytesAndEntityTag()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var gzip = await GetAsync("/resource?gzip", cancellationToken);
        using var secondGzip = await GetAsync("/resource?gzip", cancellationToken);
        var bytes = await gzip.Content.ReadAsByteArrayAsync(cancellationToken);
        var secondBytes = await secondGzip.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(gzip.Headers.ETag, secondGzip.Headers.ETag);
        Assert.Equal(bytes, secondBytes);
    }

    [Fact]
    public async Task Get_GzipRepresentation_DecodedMetaVersionEqualsEntityTag()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var gzip = await GetAsync("/resource?gzip", cancellationToken);
        var bytes = await gzip.Content.ReadAsByteArrayAsync(cancellationToken);
        await using var plain = new GZipStream(new MemoryStream(bytes), CompressionMode.Decompress);
        using var body = await JsonDocument.ParseAsync(plain, cancellationToken: cancellationToken);

        // Assert
        Assert.Equal(
            Assert
                .IsType<EntityTagHeaderValue>(gzip.Headers.ETag, exactMatch: false)
                .ToString(),
            body
                .RootElement
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());
    }

    [Fact]
    public async Task Put_IfMatchTagOfOtherEncoding_Returns412()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        using var gzip = await GetAsync("/resource?gzip", cancellationToken);
        var gzipTag = Assert
            .IsType<EntityTagHeaderValue>(gzip.Headers.ETag, exactMatch: false)
            .ToString();

        // Act
        using var different = await SendAsync(HttpMethod.Put, "/resource", gzipTag, null, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.PreconditionFailed, different.StatusCode);
    }

    [Fact]
    public async Task Put_CommittedBytesEqualReceivedBytes_ReturnsBodyWithValidatorHeaders()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var bytes = await ReadSelectedBytesAsync(cancellationToken);
        using var request = new HttpRequestMessage(HttpMethod.Put, new Uri("/resource?preserved", UriKind.Relative));
        request.Content = new ByteArrayContent(bytes);

        // Act
        using var response = await Client.SendAsync(request, cancellationToken);
        var returned = await response.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(response.Headers.ETag);
        Assert.True(response.Content.Headers.LastModified.HasValue);
        Assert.Equal(bytes, returned);
    }

    [Fact]
    public async Task Put_CommittedBytesDifferFromReceivedBytes_ReturnsBodyWithoutValidatorHeaders()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var bytes = await ReadSelectedBytesAsync(cancellationToken);
        using var request = new HttpRequestMessage(
            HttpMethod.Put,
            new Uri("/resource?preserved&transformed", UriKind.Relative));

        request.Content = new ByteArrayContent(bytes);

        // Act
        using var response = await Client.SendAsync(request, cancellationToken);
        var returned = await response.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(response.Headers.ETag);
        Assert.False(response.Content.Headers.LastModified.HasValue);
        Assert.Equal(bytes, returned);
    }

    [Fact]
    public async Task WriteAsync_MethodNotSpelledAsUppercaseHead_WritesTheBody()
    {
        // Arrange
        var selected = CreateSubjectRepresentation();
        var http = new DefaultHttpContext();
        await using var buffer = new MemoryStream();
        http.Response.Body = buffer;
        http.Request.Method = "Head";

        // Act
        await selected.WriteAsync(http);

        // Assert
        Assert.Equal(http.Response.ContentLength, buffer.Length);
        Assert.True(buffer.Length > 0);
    }

    [Fact]
    public async Task WritePutAsync_MethodNotSpelledAsUppercasePut_ThrowsInvalidOperation()
    {
        // Arrange
        var selected = CreateSubjectRepresentation();
        var http = new DefaultHttpContext();
        await using var buffer = new MemoryStream();
        http.Response.Body = buffer;
        http.Request.Method = "put";
        var bytes = "{}"u8.ToArray();

        // Act
        var failure = await Record.ExceptionAsync(() => selected.WritePutAsync(http, bytes, bytes));

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
    }

    [Fact]
    public void Create_DifferentRevision_ProducesDifferentEntityTag()
    {
        // Arrange
        var projected = new JsonObject { ["id"] = "a" };
        var first = ScimSelectedRepresentation.Create(projected, 1, s_scope, "v1", true);

        // Act
        var other = ScimSelectedRepresentation.Create(projected, 2, s_scope, "v1", true);

        // Assert
        Assert.NotEqual(first.EntityTag, other.EntityTag);
    }

    [Fact]
    public void Create_DifferentVariant_ProducesDifferentEntityTag()
    {
        // Arrange
        var projected = new JsonObject { ["id"] = "a" };
        var first = ScimSelectedRepresentation.Create(projected, 1, s_scope, "v1", true);

        // Act
        var other = ScimSelectedRepresentation.Create(projected, 1, s_scope, "v2", true);

        // Assert
        Assert.NotEqual(first.EntityTag, other.EntityTag);
    }

    [Fact]
    public void Create_VersionOmittedFromProjection_ProducesDifferentEntityTag()
    {
        // Arrange
        var projected = new JsonObject { ["id"] = "a" };
        var first = ScimSelectedRepresentation.Create(projected, 1, s_scope, "v1", true);

        // Act
        var other = ScimSelectedRepresentation.Create(projected, 1, s_scope, "v1", false);

        // Assert
        Assert.NotEqual(first.EntityTag, other.EntityTag);
    }

    [Fact]
    public void Create_DifferentProvisioningSource_ProducesDifferentEntityTag()
    {
        // Arrange
        var projected = new JsonObject { ["id"] = "a" };
        var first = ScimSelectedRepresentation.Create(projected, 1, s_scope, "v1", true);
        var foreign = new ScimProvisioningScope("tenant", "foreign", "actor");

        // Act
        var other = ScimSelectedRepresentation.Create(projected, 1, foreign, "v1", true);

        // Assert
        Assert.NotEqual(first.EntityTag, other.EntityTag);
    }

    [Fact]
    public void Create_DifferentProjectedContent_ProducesDifferentEntityTag()
    {
        // Arrange
        var projected = new JsonObject { ["id"] = "a" };
        var first = ScimSelectedRepresentation.Create(projected, 1, s_scope, "v1", true);
        projected["extra"] = "derived";

        // Act
        var other = ScimSelectedRepresentation.Create(projected, 1, s_scope, "v1", true);

        // Assert
        Assert.NotEqual(first.EntityTag, other.EntityTag);
    }

    [Fact]
    public void Create_VersionIncluded_LeavesTheProjectedObjectWithoutMeta()
    {
        // Arrange
        var projected = new JsonObject { ["id"] = "a" };

        // Act
        _ = ScimSelectedRepresentation.Create(projected, 1, s_scope, "v1", true);

        // Assert
        Assert.False(projected.ContainsKey("meta"));
    }

    private static ScimSelectedRepresentation CreateSubjectRepresentation() => ScimSelectedRepresentation.Create(
        new JsonObject { ["id"] = "subject" },
        1,
        s_scope,
        "codec1",
        false);

    private async Task<byte[]> ReadSelectedBytesAsync(
        CancellationToken cancellationToken
    )
    {
        using var read = await GetAsync("/resource", cancellationToken);
        return await read.Content.ReadAsByteArrayAsync(cancellationToken);
    }

    private Task<HttpResponseMessage> GetAsync(
        string target,
        CancellationToken cancellationToken
    ) => SendAsync(HttpMethod.Get, target, null, null, cancellationToken);

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string target,
        string? ifMatch,
        string? ifNoneMatch,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(method, new Uri(target, UriKind.Relative));
        request.Headers.Add("Accept-Encoding", "gzip");
        if (ifMatch is not null)
        {
            request.Headers.Add("If-Match", ifMatch);
        }

        if (ifNoneMatch is not null)
        {
            request.Headers.Add("If-None-Match", ifNoneMatch);
        }

        return await Client.SendAsync(request, cancellationToken);
    }

    private static async Task<JsonDocument> BodyAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken
    )
    {
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
    }
}
