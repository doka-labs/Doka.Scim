namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed partial class ScimSearchHttpTests
{
    [Theory]
    [InlineData("name.givenName eq \"Confidential\"")]
    [InlineData("addresses.locality eq \"Confidential\"")]
    [InlineData("phoneNumbers.value eq \"Confidential\"")]
    [InlineData("ims.value eq \"Confidential\"")]
    [InlineData("emails.display eq \"Confidential\"")]
    [InlineData("USERNAME eq \"Confidential@example.test\"")]
    public async Task List_PersonalUserAttributeInTheRequestUri_IsForbiddenAsSensitive(
        string filter
    )
    {
        // Arrange
        var url = "Users?filter=" + Uri.EscapeDataString(filter);

        // Act
        var reply = await ReplyAsync(url, "privacy", TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, reply.Status);
        Assert.Equal("sensitive", reply.ScimType);
    }

    [Theory]
    [InlineData("userName eq \"plain\"")]
    [InlineData("displayName eq \"Plain\"")]
    [InlineData("emails.type eq \"work\"")]
    [InlineData("addresses[type eq \"home\"]")]
    public async Task List_UserNameWithoutAtSignOrNonPersonalAttributeInTheRequestUri_IsAccepted(
        string filter
    )
    {
        // Arrange
        var url = "Users?filter=" + Uri.EscapeDataString(filter);

        // Act
        var reply = await ReplyAsync(url, "privacy", TestContext.Current.CancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, reply.Status);
    }
}
