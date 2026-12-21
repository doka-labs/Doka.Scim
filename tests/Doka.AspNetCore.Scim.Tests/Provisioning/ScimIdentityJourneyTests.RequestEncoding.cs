namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string EncodedDisplay = "M\u00fcller";

    private static readonly byte[] s_encodingUser = Encoding.UTF8.GetBytes(
        "{\"schemas\":[\"urn:ietf:params:scim:schemas:core:2.0:User\"],\"userName\":\"encoding\",\"displayName\":\""
        + EncodedDisplay
        + "\"}");

    [Fact]
    public async Task PatchUser_UnsupportedMediaType_Returns415AdvertisingAcceptPatchWithoutChanges()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreateActiveUserAsync(cancellationToken);

        // Act
        using var rejected = await PatchActiveAsync(target, "text/plain", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, rejected.StatusCode);
        Assert.Equal(
            "application/scim+json, application/json",
            string.Join(", ", rejected.Headers.GetValues("Accept-Patch")));

        Assert.True(await ReadActiveAsync(target, cancellationToken));
    }

    [Theory]
    [InlineData("application/json")]
    [InlineData("application/scim+json")]
    public async Task PatchUser_AcceptedMediaTypeAfterARejection_AppliesThePatch(
        string format
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var target = await CreateActiveUserAsync(cancellationToken);
        using var rejected = await PatchActiveAsync(target, "text/plain", cancellationToken);

        // Act
        using var accepted = await PatchActiveAsync(target, format, cancellationToken);

        // Assert
        Assert.True(accepted.IsSuccessStatusCode);
        Assert.False(await ReadActiveAsync(target, cancellationToken));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("application/json; charset=iso-8859-1")]
    [InlineData("application/scim+json; charset=\"utf-16\"")]
    [InlineData("application/scim+json; charset=custom")]
    public async Task PostUser_InvalidUtf8BytesWithAJsonMediaType_Returns400InvalidSyntax(
        string? mediaType
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var rejected = await PostRawUserAsync(InvalidUtf8User(), mediaType, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        using var error = await AssertScimErrorDocumentAsync(rejected, "400", cancellationToken);
        Assert.Equal(
            "invalidSyntax",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    [Fact]
    public async Task PostUser_InvalidUtf8BytesAsTextPlain_Returns415AdvertisingAccept()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var rejected = await PostRawUserAsync(InvalidUtf8User(), "text/plain", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, rejected.StatusCode);
        using var error = await AssertScimErrorDocumentAsync(rejected, "415", cancellationToken);
        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
        Assert.Equal(
            "application/scim+json, application/json",
            string.Join(", ", rejected.Headers.GetValues("Accept")));

        Assert.False(rejected.Headers.Contains("Accept-Encoding"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("application/json; charset=iso-8859-1")]
    [InlineData("application/scim+json; charset=\"utf-16\"")]
    [InlineData("application/scim+json; charset=custom")]
    [InlineData("text/plain")]
    public async Task PostUser_InvalidUtf8Bytes_CommitsNothing(
        string? mediaType
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var rejected = await PostRawUserAsync(InvalidUtf8User(), mediaType, cancellationToken);

        // Assert
        await using var lifetime = App.Services.CreateAsyncScope();
        var db = lifetime.ServiceProvider.GetRequiredService<HostContext>();
        Assert.False(
            await db
                .Set<ScimUser>()
                .AnyAsync(cancellationToken));

        Assert.False(
            await db
                .Set<ScimJournalEntry>()
                .AnyAsync(cancellationToken));
    }

    [Theory]
    [InlineData(null, HttpStatusCode.BadRequest)]
    [InlineData("application/json; charset=iso-8859-1", HttpStatusCode.BadRequest)]
    [InlineData("application/scim+json; charset=\"utf-16\"", HttpStatusCode.BadRequest)]
    [InlineData("application/scim+json; charset=custom", HttpStatusCode.BadRequest)]
    [InlineData("text/plain", HttpStatusCode.UnsupportedMediaType)]
    public async Task PostUser_RepeatedUtf8ByteOrderMark_IsRejected(
        string? mediaType,
        HttpStatusCode status
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var repeatedMark = await PostRawUserAsync(
            [.. Encoding.UTF8.Preamble, .. Encoding.UTF8.Preamble, .. s_encodingUser],
            mediaType,
            cancellationToken);

        // Assert
        Assert.Equal(status, repeatedMark.StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("application/json; charset=iso-8859-1")]
    [InlineData("application/scim+json; charset=\"utf-16\"")]
    [InlineData("application/scim+json; charset=custom")]
    public async Task PostUser_SingleUtf8ByteOrderMarkWithAJsonMediaType_CreatesTheUser(
        string? mediaType
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var valid = await PostRawUserAsync(
            [.. Encoding.UTF8.Preamble, .. s_encodingUser],
            mediaType,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, valid.StatusCode);
        using var stored = await ReadAsync(valid, cancellationToken);
        Assert.Equal(
            EncodedDisplay,
            stored
                .RootElement
                .GetProperty("displayName")
                .GetString());

        Assert.Equal(1, await CountJournalEntriesAsync(cancellationToken));
    }

    [Fact]
    public async Task PostUser_SingleUtf8ByteOrderMarkAsTextPlain_Returns415WithoutJournal()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var valid = await PostRawUserAsync(
            [.. Encoding.UTF8.Preamble, .. s_encodingUser],
            "text/plain",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, valid.StatusCode);
        Assert.Equal(0, await CountJournalEntriesAsync(cancellationToken));
    }

    private static byte[] InvalidUtf8User()
    {
        var invalid = (byte[])s_encodingUser.Clone();
        invalid[Array.IndexOf(invalid, (byte)0xC3)] = 0xFF;

        return invalid;
    }

    private async Task<HttpResponseMessage> PostRawUserAsync(
        byte[] payload,
        string? mediaType,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("Users", UriKind.Relative));
        request.Content = new ByteArrayContent(payload);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "source-a");
        if (mediaType is not null)
        {
            request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(mediaType);
        }

        return await Client.SendAsync(request, cancellationToken);
    }

    private static async Task<JsonDocument> AssertScimErrorDocumentAsync(
        HttpResponseMessage rejected,
        string status,
        CancellationToken cancellationToken
    )
    {
        Assert.Equal("application/scim+json", rejected.Content.Headers.ContentType?.ToString());
        var error = await ReadAsync(rejected, cancellationToken);
        Assert.Equal(
            "urn:ietf:params:scim:api:messages:2.0:Error",
            Assert
                .Single(
                    error
                        .RootElement
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(
            status,
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        return error;
    }

    private async Task<Uri> CreateActiveUserAsync(
        CancellationToken cancellationToken
    )
    {
        var (id, _) = await CreateResourceAsync(
            "Users",
            """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"patch-format","active":true}""",
            "source-a",
            cancellationToken);

        return new Uri("Users/" + id, UriKind.Relative);
    }

    private async Task<HttpResponseMessage> PatchActiveAsync(
        Uri target,
        string mediaType,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(HttpMethod.Patch, target);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "source-a");
        request.Content = new StringContent(
            """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
            + """{"op":"replace","path":"active","value":false}]}""",
            Encoding.UTF8,
            mediaType);

        return await Client.SendAsync(request, cancellationToken);
    }

    private async Task<bool> ReadActiveAsync(
        Uri target,
        CancellationToken cancellationToken
    )
    {
        using var read = await SendAsync(HttpMethod.Get, target.OriginalString, "source-a", cancellationToken);
        using var user = await ReadAsync(read, cancellationToken);

        return user
            .RootElement
            .GetProperty("active")
            .GetBoolean();
    }
}
