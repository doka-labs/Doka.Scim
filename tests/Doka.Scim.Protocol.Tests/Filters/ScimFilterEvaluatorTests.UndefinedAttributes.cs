namespace Doka.Scim.Protocol.Tests.Filters;

public sealed partial class ScimFilterEvaluatorTests
{
    private const string EnterpriseExtension = "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User";

    private const string FinanceDepartment =
        """{"urn:ietf:params:scim:schemas:extension:enterprise:2.0:User":{"department":"Finance"}}""";

    private const string WorkEmailOnly = """{"emails":[{"type":"work"}]}""";

    [Fact]
    public void Bind_QualifiedExtensionAttribute_MatchesWithoutCaseSensitivity()
    {
        // Act
        var matched = Evaluate(
            EnterpriseExtension + ":department eq \"finance\"",
            FinanceDepartment,
            ScimIdentityResourceTypes.User);

        // Assert
        Assert.True(matched);
    }

    [Fact]
    public void Bind_UndefinedAttributeEqualsNullAcrossResourceTypes_DoesNotMatch()
    {
        // Act
        var matched = Evaluate(
            "department eq null",
            FinanceDepartment,
            ScimIdentityResourceTypes.User,
            multiType: true);

        // Assert
        Assert.False(matched);
    }

    [Fact]
    public void Bind_UndefinedAttributeForASingleResourceType_ThrowsScimProtocolException()
    {
        // Act
        var error = Record.Exception(() => Evaluate(
            "department pr",
            FinanceDepartment,
            ScimIdentityResourceTypes.User));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
    }

    [Fact]
    public void Bind_DeclaredButUnassignedAttributeEqualsNull_Matches()
    {
        // Act
        var matched = Evaluate("title eq null", FinanceDepartment, ScimIdentityResourceTypes.User);

        // Assert
        Assert.True(matched);
    }

    [Fact]
    public void Bind_UndefinedChildEqualsNullInsideAValuePathAcrossResourceTypes_DoesNotMatch()
    {
        // Act
        var matched = Evaluate(
            "emails[department eq null]",
            WorkEmailOnly,
            ScimIdentityResourceTypes.User,
            multiType: true);

        // Assert
        Assert.False(matched);
    }

    [Fact]
    public void Bind_UndefinedChildPresenceOrMetConditionInsideAValuePathAcrossResourceTypes_Matches()
    {
        // Act
        var matched = Evaluate(
            "emails[department pr or type eq \"work\"]",
            WorkEmailOnly,
            ScimIdentityResourceTypes.User,
            multiType: true);

        // Assert
        Assert.True(matched);
    }

    [Fact]
    public void Bind_NegatedUndefinedChildPresenceWithoutAnyOccurrenceAcrossResourceTypes_DoesNotMatch()
    {
        // Act
        var matched = Evaluate("emails[not (department pr)]", "{}", ScimIdentityResourceTypes.User, multiType: true);

        // Assert
        Assert.False(matched);
    }

    [Fact]
    public void Bind_UndefinedChildInsideAValuePathForASingleResourceType_ThrowsScimProtocolException()
    {
        // Act
        var error = Record.Exception(() => Evaluate(
            "emails[department eq null]",
            WorkEmailOnly,
            ScimIdentityResourceTypes.User));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
    }

    [Fact]
    public void Bind_InvalidBranchInsideAValuePathWithoutCandidates_ThrowsScimProtocolException()
    {
        // Act
        var error = Record.Exception(() => Evaluate(
            "emails[type pr or primary gt true]",
            "{}",
            ScimIdentityResourceTypes.User));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
    }

    [Fact]
    public void Bind_PasswordComparisonInALaterBranch_ThrowsInvalidOperationException()
    {
        // Act
        var error = Record.Exception(() => Evaluate(
            "active pr or password eq \"abc\"",
            "{}",
            ScimIdentityResourceTypes.User));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }
}
