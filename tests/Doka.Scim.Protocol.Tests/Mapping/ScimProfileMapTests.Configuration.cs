using Doka.Scim.Protocol.Mapping;

namespace Doka.Scim.Protocol.Tests.Mapping;

public sealed partial class ScimProfileMapTests
{
    [Fact]
    public void Text_SourceSelectorReadingACapturedInstance_ThrowsArgumentException()
    {
        // Arrange
        var map = TypedSourceMap();
        var other = new WireUser("foreign", new WireName("foreign"));

        // Act
        var error = Record.Exception(() => map.Text<WireUser>(_ => other.Login, target => target.Login));

        // Assert
        Assert.Equal(
            "source",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }

    [Fact]
    public void Text_SourceSelectorCallingAMethod_ThrowsArgumentException()
    {
        // Arrange
        var map = TypedSourceMap();

        // Act
        var error = Record.Exception(() => map.Text<WireUser>(user => user.ToString(), target => target.Login));

        // Assert
        Assert.Equal(
            "source",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }

    [Fact]
    public void Text_InvalidSourcePath_ThrowsNamingProfileGenerationAndAssignmentWithoutEchoingTheInput()
    {
        // Arrange
        var map = HrProfileWithLogin();

        // Act
        var error = Record.Exception(() => map.Text("invalid [private-input]", account => account.Department));

        // Assert
        var invalid = Assert.IsType<ArgumentException>(error);
        Assert.Contains("hr-profile", invalid.Message, StringComparison.Ordinal);
        Assert.Contains("v4", invalid.Message, StringComparison.Ordinal);
        Assert.Contains("assignment 2", invalid.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("private-input", invalid.Message, StringComparison.Ordinal);
        Assert.Equal("source", invalid.ParamName);
    }

    [Fact]
    public void Text_DestinationAssignedTwiceAfterARejectedAssignment_ThrowsNamingTheSameAssignmentNumber()
    {
        // Arrange
        var map = HrProfileWithLogin();
        _ = Record.Exception(() => map.Text("invalid [private-input]", account => account.Department));

        // Act
        var error = Record.Exception(() => map.Text("title", account => account.Login));

        // Assert
        var duplicate = Assert.IsType<ArgumentException>(error);
        Assert.Contains("hr-profile", duplicate.Message, StringComparison.Ordinal);
        Assert.Contains("v4", duplicate.Message, StringComparison.Ordinal);
        Assert.Contains("assignment 2", duplicate.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("private-input", duplicate.Message, StringComparison.Ordinal);
        Assert.Equal("destination", duplicate.ParamName);
    }

    [Fact]
    public void ManagedProfileConstructor_ManagedFieldWithoutOwner_ThrowsNamingProfileAndField()
    {
        // Arrange
        var projection = LoginAndFirstNameProjection();

        // Act
        var error = Record.Exception(() => new ScimManagedProfile<Account>(
            "tenant",
            "app",
            4,
            projection,
            [new ScimProfileOwner(nameof(Account.Login), ["directory"])]));

        // Assert
        var missingOwner = Assert.IsType<ArgumentException>(error);
        Assert.Contains("hr-profile", missingOwner.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(Account.FirstName), missingOwner.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ManagedProfileConstructor_OwnerWithoutSources_KeepsTheEmptySourceList()
    {
        // Arrange
        var projection = LoginAndFirstNameProjection();

        // Act
        var profile = new ScimManagedProfile<Account>(
            "tenant",
            "app",
            4,
            projection,
            [
                new ScimProfileOwner(nameof(Account.Login), ["directory"]),
                new ScimProfileOwner(nameof(Account.FirstName), []),
            ]);

        // Assert
        Assert.Empty(profile.Owners[1].Sources);
    }

    [Fact]
    public void ManagedProfileConstructor_ProjectionWithoutManagedFields_HasNoOwners()
    {
        // Arrange
        var withdrawn = new ScimProfileMap<Account>(ScimIdentityResourceTypes.User, "hr-profile", "v5").Compile();

        // Act
        var profile = new ScimManagedProfile<Account>("tenant", "app", 5, withdrawn, []);

        // Assert
        Assert.Empty(profile.Owners);
    }

    [Theory]
    [InlineData("password")]
    [InlineData("active")]
    [InlineData("urn:ietf:params:scim:schemas:core:2.0:User:active")]
    [InlineData("groups")]
    [InlineData("emails.value")]
    public void Convert_ProtectedStatusRightsOrAmbiguousListSource_ThrowsArgumentException(
        string field
    )
    {
        // Arrange
        var builder = new ScimProfileMap<Account>(ScimIdentityResourceTypes.User, "profile", "v1");

        // Act
        var error = Record.Exception(() => builder.Convert(field, account => account.Login, value => value.ToString()));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    private static ScimProfileMap<Account> HrProfileWithLogin()
        => new ScimProfileMap<Account>(ScimIdentityResourceTypes.User, "hr-profile", "v4").Text(
            "userName",
            account => account.Login);

    private static ScimProfileProjection<Account> LoginAndFirstNameProjection()
        => new ScimProfileMap<Account>(ScimIdentityResourceTypes.User, "hr-profile", "v4")
            .Text("userName", account => account.Login)
            .Text("name.givenName", account => account.FirstName)
            .Compile();
}
