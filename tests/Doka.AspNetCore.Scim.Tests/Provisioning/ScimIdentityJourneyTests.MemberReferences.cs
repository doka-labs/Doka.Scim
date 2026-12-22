namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    [Theory]
    [InlineData("""{"value":"{0}"}""")]
    [InlineData("""{"value":"{0}","type":"User"}""")]
    public async Task PostGroup_MemberWithoutReference_ReturnsTheMemberWithTypeAndReference(
        string member
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var userId = await CreateStandardMemberAsync(cancellationToken);
        var body = """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:Group"],"displayName":"Staff","members":[
            """
            + member.Replace("{0}", userId, StringComparison.Ordinal)
            + "]}";

        // Act
        using var grouped = await SendAsync(HttpMethod.Post, "Groups", "binary", body, cancellationToken);
        using var group = await ReadAsync(grouped, cancellationToken);
        using var read = await SendAsync(
            HttpMethod.Get,
            "Groups/"
            + group
                .RootElement
                .GetProperty("id")
                .GetString(),
            "binary",
            cancellationToken);

        using var stored = await ReadAsync(read, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, grouped.StatusCode);
        Assert.Equal(
            group
                .RootElement
                .GetProperty("meta")
                .GetProperty("version")
                .GetString(),
            stored
                .RootElement
                .GetProperty("meta")
                .GetProperty("version")
                .GetString());

        foreach (var document in new[] { group, stored })
        {
            var returned = Assert.Single(
                document
                    .RootElement
                    .GetProperty("members")
                    .EnumerateArray());

            Assert.Equal("User", StandardValue(returned, "type"));
            Assert.EndsWith("Users/" + userId, StandardValue(returned, "$ref"), StringComparison.Ordinal);
        }
    }
}
