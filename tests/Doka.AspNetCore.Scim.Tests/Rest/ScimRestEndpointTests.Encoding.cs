namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    [Fact]
    public async Task Patch_Utf8BodyWithAByteOrderMark_AppliesThePatch()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        byte[] body = [0xEF, 0xBB, 0xBF, .. """{"display":"Changed"}"""u8];

        // Act
        var status = await host.SendBytesAsync(HttpMethod.Patch, "/users/P-1", body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        var read = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);
        Assert.Equal(
            "Changed",
            read
                .Body
                .GetProperty("display")
                .GetString());
    }

    [Theory]
    [InlineData("utf-8-ill-formed")]
    [InlineData("utf-16")]
    [InlineData("utf-32")]
    public async Task Patch_BodyThatIsNoWellFormedUtf8_Returns400AndKeepsTheUser(
        string encoding
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        const string patch = """{"display":"Changed"}""";
        var body = encoding switch
        {
            "utf-16" => Encoding.Unicode.GetBytes(patch),
            "utf-32" => Encoding.UTF32.GetBytes(patch),
            _ => [.. "{\"display\":\""u8, 0xC3, 0x28, .. "\"}"u8],
        };

        // Act
        var status = await host.SendBytesAsync(HttpMethod.Patch, "/users/P-1", body, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        var read = await host.SendAsync(HttpMethod.Get, "/users/P-1", cancellationToken);
        Assert.Equal(
            "Alice",
            read
                .Body
                .GetProperty("display")
                .GetString());
    }
}
