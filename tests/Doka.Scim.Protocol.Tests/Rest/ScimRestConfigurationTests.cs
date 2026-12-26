using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Importing;
using Doka.Scim.Protocol.Rest;

namespace Doka.Scim.Protocol.Tests.Rest;

public sealed class ScimRestConfigurationTests
{
    private static ScimImportMap UserMap => new(
        ScimIdentityResourceTypes.User,
        [new ScimImportField(["login"], new ScimFilterPath(null, "userName", null))]);

    [Fact]
    public void Resource_ExternalIdKey_BindsTheKeyPath()
    {
        // Act
        var resource = new ScimRestResource(UserMap, ["number"], new ScimFilterPath(null, "externalId", null));

        // Assert
        Assert.Equal("externalId", resource.Key.Path);
        Assert.Equal(["number"], resource.KeyField);
    }

    [Theory]
    [InlineData("id")]
    [InlineData("emails")]
    [InlineData("active")]
    [InlineData("password")]
    public void Resource_KeyAttributeThatIsNoReadableWritableSingleText_Throws(
        string attribute
    )
    {
        // Act
        var error = Record.Exception(() => new ScimRestResource(
            UserMap,
            ["number"],
            new ScimFilterPath(null, attribute, null)));

        // Assert
        var argument = Assert.IsType<ArgumentException>(error);
        Assert.Equal("keyAttribute", argument.ParamName);
    }

    [Fact]
    public void Resource_SubAttributeOfAMultiValuedKey_Throws()
    {
        // Act
        var error = Record.Exception(() => new ScimRestResource(
            UserMap,
            ["number"],
            new ScimFilterPath(null, "emails", "value")));

        // Assert
        Assert.Equal(
            "keyAttribute",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }

    [Fact]
    public void Resource_MemberKeysOnAUserFormat_Throws()
    {
        // Act
        var error = Record.Exception(() => new ScimRestResource(
            UserMap,
            ["number"],
            new ScimFilterPath(null, "externalId", null),
            ["members"]));

        // Assert
        Assert.Equal(
            "memberKeysField",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }

    [Theory]
    [InlineData("hr/users")]
    [InlineData("..")]
    [InlineData("h r")]
    public void Channel_PrefixThatIsNoSingleSegment_Throws(
        string prefix
    )
    {
        // Arrange
        var users = new ScimRestResource(UserMap, ["number"], new ScimFilterPath(null, "externalId", null));

        // Act
        var error = Record.Exception(() => new ScimRestChannelOptions(prefix, users, null));

        // Assert
        Assert.Equal(
            "prefix",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }

    [Fact]
    public void Channel_GroupMembersWithoutAUserCollection_Throws()
    {
        // Arrange
        var groups = new ScimRestResource(
            new ScimImportMap(ScimIdentityResourceTypes.Group, []),
            ["code"],
            new ScimFilterPath(null, "externalId", null),
            ["members"]);

        // Act
        var error = Record.Exception(() => new ScimRestChannelOptions("hr", null, groups));

        // Assert
        Assert.Equal(
            "users",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }

    [Fact]
    public void Channel_UserCollectionOfAGroupType_Throws()
    {
        // Arrange
        var groups = new ScimRestResource(
            new ScimImportMap(ScimIdentityResourceTypes.Group, []),
            ["code"],
            new ScimFilterPath(null, "externalId", null));

        // Act
        var error = Record.Exception(() => new ScimRestChannelOptions("hr", groups, null));

        // Assert
        Assert.Equal(
            "users",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }

    [Fact]
    public void Channel_GroupCollectionOfAUserType_Throws()
    {
        // Arrange
        var users = new ScimRestResource(UserMap, ["number"], new ScimFilterPath(null, "externalId", null));

        // Act
        var error = Record.Exception(() => new ScimRestChannelOptions("hr", null, users));

        // Assert
        Assert.Equal(
            "groups",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }

    [Fact]
    public void Channel_RetentionOfZero_Throws()
    {
        // Arrange
        var users = new ScimRestResource(UserMap, ["number"], new ScimFilterPath(null, "externalId", null));

        // Act
        var error = Record.Exception(() => new ScimRestChannelOptions("hr", users, null)
        {
            IdempotencyRetention = TimeSpan.Zero,
        });

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
    }

    [Fact]
    public void Parse_KeyLongerThan255Characters_Throws400Unacceptable()
    {
        // Act
        var error = Record.Exception(() => ScimRestIdempotency.Parse(["\"" + new string('k', 256) + "\""]));

        // Assert
        var problem = Assert.IsType<ScimRestProblemException>(error);
        Assert.Equal(ScimHttpStatusCodes.BadRequest, problem.Status);
        Assert.Equal(ScimRestProblemCodes.IdempotencyKeyUnacceptable, problem.Code);
    }

    [Fact]
    public void Parse_EmptyString_Throws400UnacceptableNotMalformed()
    {
        // Act
        var error = Record.Exception(() => ScimRestIdempotency.Parse(["\"\""]));

        // Assert
        var problem = Assert.IsType<ScimRestProblemException>(error);
        Assert.Equal(ScimHttpStatusCodes.BadRequest, problem.Status);
        Assert.Equal(ScimRestProblemCodes.IdempotencyKeyUnacceptable, problem.Code);
        Assert.Equal("The Idempotency-Key is empty; a key must identify the request it belongs to.", problem.Message);
    }

    [Theory]
    [InlineData("\"k-1\"", "k-1")]
    [InlineData(" \"a\\\"b\\\\c\" ", "a\"b\\c")]
    [InlineData("\"k-1\";a", "k-1")]
    [InlineData("\"k-1\"; a=1;b=-2.5;c=\"x\";d=tok/en;e=:AQ==:;f=?0;g=@1;h=%\"%c3%a9\";*i=*", "k-1")]
    public void Parse_StructuredFieldString_ReturnsTheUnescapedKey(
        string field,
        string expected
    )
    {
        // Act
        var key = ScimRestIdempotency.Parse([field]);

        // Assert
        Assert.Equal(expected, key);
    }

    [Theory]
    [InlineData("k-1")]
    [InlineData("42")]
    [InlineData("4.2")]
    [InlineData("?1")]
    [InlineData(":AQ==:")]
    [InlineData("@1")]
    [InlineData("%\"a\"")]
    public void Parse_ItemThatIsNoString_Throws400Malformed(
        string field
    )
    {
        // Act
        var error = Record.Exception(() => ScimRestIdempotency.Parse([field]));

        // Assert
        var problem = Assert.IsType<ScimRestProblemException>(error);
        Assert.Equal(ScimHttpStatusCodes.BadRequest, problem.Status);
        Assert.Equal(ScimRestProblemCodes.IdempotencyKeyMalformed, problem.Code);
        Assert.Contains("not another item type", problem.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"a\\nb\"")]
    [InlineData("\"a\u00e9\"")]
    [InlineData("\"a\"b\"")]
    [InlineData("\"k-1")]
    [InlineData("\"k-1\";A=1")]
    [InlineData("\"k-1\";a=")]
    [InlineData("\"k-1\";a=1.2345")]
    [InlineData("\"k-1\";a=@1.5")]
    [InlineData("\"k-1\";a=%\"%C3%A9\"")]
    [InlineData("\"k-1\";a=%\"%ff\"")]
    [InlineData("\"k-1\" x")]
    [InlineData("\t\"k-1\"")]
    [InlineData("")]
    public void Parse_FieldThatIsNoValidStructuredFieldItem_Throws400Malformed(
        string field
    )
    {
        // Act
        var error = Record.Exception(() => ScimRestIdempotency.Parse([field]));

        // Assert
        var problem = Assert.IsType<ScimRestProblemException>(error);
        Assert.Equal(ScimHttpStatusCodes.BadRequest, problem.Status);
        Assert.Equal(ScimRestProblemCodes.IdempotencyKeyMalformed, problem.Code);
        Assert.Contains("no valid structured field item", problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Parse_TwoFieldLines_Throws400()
    {
        // Act
        var error = Record.Exception(() => ScimRestIdempotency.Parse(["\"a\"", "\"b\""]));

        // Assert
        Assert.Equal(
            ScimHttpStatusCodes.BadRequest,
            Assert.IsType<ScimRestProblemException>(error)
                .Status);
    }
}
