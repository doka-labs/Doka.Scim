namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    private const string GroupSchema = "urn:ietf:params:scim:schemas:core:2.0:Group";

    [Theory]
    [InlineData("PUT", """{"title":"Team","members":["P-1"]}""")]
    [InlineData("PATCH", """{"members":["P-1"]}""")]
    public async Task ChangeOfMemberKeys_GroupWithANestedGroup_KeepsTheNestedGroup(
        string method,
        string record
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var alice = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        var inner = await CreateScimGroupAsync(host, """{"displayName":"Inner" """, cancellationToken);
        var team = await CreateScimGroupAsync(
            host,
            $$"""{"displayName":"Team","externalId":"G-1","members":[{"value":"{{inner}}","type":"Group"}]""",
            cancellationToken);

        // Act
        var answer = await host.SendAsync(new HttpMethod(method), "/groups/G-1", cancellationToken, record);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answer.Status);
        Assert.Equal(
            ["P-1"],
            answer
                .Body
                .GetProperty("members")
                .EnumerateArray()
                .Select(key => key.GetString()));

        var group = await host.ReadScimAsync("/Groups/" + team, cancellationToken);
        Assert.Equal(
            new[] { alice, inner }.Order(StringComparer.Ordinal),
            group
                .GetProperty("members")
                .EnumerateArray()
                .Select(member => member
                    .GetProperty("value")
                    .GetString())
                .Order(StringComparer.Ordinal));
    }

    private static async Task<string> CreateScimGroupAsync(
        ScimRestTestHost host,
        string members,
        CancellationToken cancellationToken
    )
    {
        var group = await host.Scim.ReadAsync(
            HttpMethod.Post,
            "/Groups",
            HttpStatusCode.Created,
            cancellationToken,
            "{\"schemas\":[\"" + GroupSchema + "\"]," + members.TrimStart('{') + "}");

        return group
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The group has no id.");
    }
}
