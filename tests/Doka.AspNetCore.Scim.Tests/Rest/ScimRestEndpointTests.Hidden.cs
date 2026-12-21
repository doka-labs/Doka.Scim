using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    [Theory]
    [InlineData(false, "department", """{"display":"Changed","department":"Ops"}""")]
    [InlineData(true, "name.middleName", """{"login":"changed","person":{"middleName":"Q"}}""")]
    public async Task Patch_MappedFieldTheChannelCannotSee_IgnoresItAndChangesTheOtherFields(
        bool formatChannel,
        string hidden,
        string body
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await ScimRestTestHost.StartAsync(
            cancellationToken,
            policy,
            channel: formatChannel
                ? FormatChannel
                : null);

        var id = await host.CreateScimUserAsync(
            "alice",
            cancellationToken,
            formatChannel
                ? Person
                : AliceUser);

        policy.CanReadField = (_, field) => !string.Equals(field, hidden, StringComparison.OrdinalIgnoreCase);
        policy.CanWriteField = policy.CanReadField;

        // Act
        var answer = await host.SendAsync(HttpMethod.Patch, "/users/P-1", cancellationToken, body);

        // Assert
        Assert.True(answer.Status == HttpStatusCode.OK, answer.Text);
        policy.CanReadField = (_, _) => true;
        policy.CanWriteField = (_, _) => true;
        var user = await host.ReadScimAsync("/Users/" + id, cancellationToken);
        Assert.Equal(
            formatChannel
                ? ("changed", "M")
                : ("Changed", "Sales"),
            formatChannel
                ? (Text(user, "userName"), Text(user.GetProperty("name"), "middleName"))
                : (Text(user, "displayName"),
                    Text(
                        user.GetProperty("urn:ietf:params:scim:schemas:extension:enterprise:2.0:User"),
                        "department")));
    }

    private static string? Text(
        JsonElement element,
        string name
    ) => element.TryGetProperty(name, out var value)
        ? value.GetString()
        : null;
}
