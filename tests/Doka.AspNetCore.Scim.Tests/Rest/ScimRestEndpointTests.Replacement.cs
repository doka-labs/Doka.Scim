using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Rest;

public sealed partial class ScimRestEndpointTests
{
    private const string ReplacedRecord = """{"personnelNumber":"P-1","login":"alice","display":"Alicia"}""";

    [Fact]
    public async Task Put_UnmappedAttributesTheChannelMayWrite_KeepTheirValuesWhileLackingMappedFieldsAreCleared()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken);
        var id = await host.CreateScimUserAsync(
            "alice",
            cancellationToken,
            """
            ,"externalId":"P-1","displayName":"Alice","title":"Engineer",
            "name":{"givenName":"Alice","familyName":"Smith","middleName":"M"},
            "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User":{"department":"Sales","costCenter":"C-7"}
            """);

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Put,
            "/users/P-1",
            cancellationToken,
            """{"personnelNumber":"P-1","login":"alice","name":{"first":"Ann"},"department":"Ops"}""");

        // Assert
        Assert.True(answer.Status == HttpStatusCode.OK, answer.Text);
        var user = await host.ReadScimAsync("/Users/" + id, cancellationToken);
        var name = user.GetProperty("name");
        var enterprise = user.GetProperty("urn:ietf:params:scim:schemas:extension:enterprise:2.0:User");
        Assert.Equal(
            ("Engineer", "M", "C-7"),
            (Text(user, "title"), Text(name, "middleName"), Text(enterprise, "costCenter")));

        Assert.Equal(
            ("Ann", null, "Ops", null),
            (Text(name, "givenName"), Text(name, "familyName"), Text(enterprise, "department"),
                Text(user, "displayName")));
    }

    [Fact]
    public async Task Put_UnmappedAttributeTheChannelMayOnlyRead_KeepsItsValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser + ""","title":"Engineer" """);
        policy.CanWriteField = (_, field) => !string.Equals(field, "title", StringComparison.OrdinalIgnoreCase);

        // Act
        var answer = await host.SendAsync(HttpMethod.Put, "/users/P-1", cancellationToken, ReplacedRecord);

        // Assert
        Assert.True(answer.Status == HttpStatusCode.OK, answer.Text);
        policy.CanWriteField = (_, _) => true;
        var user = await host.ReadScimAsync("/Users/" + id, cancellationToken);
        Assert.Equal(("Engineer", "Alicia"), (Text(user, "title"), Text(user, "displayName")));
    }

    [Fact]
    public async Task Put_UnmappedAttributeTheChannelCannotSee_KeepsItsValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser + ""","title":"Engineer" """);
        policy.CanReadField = (_, field) => !string.Equals(field, "title", StringComparison.OrdinalIgnoreCase);
        policy.CanWriteField = policy.CanReadField;

        // Act
        var answer = await host.SendAsync(HttpMethod.Put, "/users/P-1", cancellationToken, ReplacedRecord);

        // Assert
        Assert.True(answer.Status == HttpStatusCode.OK, answer.Text);
        policy.CanReadField = (_, _) => true;
        policy.CanWriteField = (_, _) => true;
        var user = await host.ReadScimAsync("/Users/" + id, cancellationToken);
        Assert.Equal(("Engineer", "Alicia"), (Text(user, "title"), Text(user, "displayName")));
    }

    [Fact]
    public async Task Put_LackingAMappedFieldTheChannelMayOnlyRead_KeepsItsValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await ScimRestTestHost.StartAsync(cancellationToken, policy);
        var id = await host.CreateScimUserAsync("alice", cancellationToken, AliceUser);
        policy.CanWriteField = (_, field) => !string.Equals(field, "name", StringComparison.OrdinalIgnoreCase)
            && !field.StartsWith("name.", StringComparison.OrdinalIgnoreCase);

        // Act
        var answer = await host.SendAsync(HttpMethod.Put, "/users/P-1", cancellationToken, ReplacedRecord);

        // Assert
        Assert.True(answer.Status == HttpStatusCode.OK, answer.Text);
        policy.CanWriteField = (_, _) => true;
        var user = await host.ReadScimAsync("/Users/" + id, cancellationToken);
        Assert.Equal(
            ("Alice", "Smith", "Alicia"),
            (Text(user.GetProperty("name"), "givenName"), Text(user.GetProperty("name"), "familyName"),
                Text(user, "displayName")));
    }
}
