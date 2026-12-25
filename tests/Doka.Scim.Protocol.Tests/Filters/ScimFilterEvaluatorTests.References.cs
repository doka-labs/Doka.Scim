using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Provisioning;

namespace Doka.Scim.Protocol.Tests.Filters;

public sealed partial class ScimFilterEvaluatorTests
{
    private const string RelativeGroupMember = """{"members":[{"$ref":"Groups/A"}]}""";

    private const string InsideVersionShapedRoot = "https://example.test/customer/v12/Groups/A";

    private const string OutsideVersionShapedRoot = "https://example.test/customer/v2/Groups/A";

    private static readonly Uri s_versionShapedRoot = new("https://example.test/customer/v12/");

    private static readonly ScimAttributeDefinition s_memberReference = ScimIdentityResourceTypes
        .Group
        .BaseSchema
        .Attributes
        .Single(a => a.Name == "members")
        .SubAttributes
        .Single(a => a.Name == "$ref");

    [Fact]
    public void Bind_ReferenceUnderAnotherVersionAliasAndHostCase_Matches()
    {
        // Arrange
        var evaluator = new ScimFilterEvaluator(serviceBase: new Uri("https://example.test/tenant/scim/v2/"));

        // Act
        var matched = Evaluate(
            "members.$ref eq \"https://EXAMPLE.test/tenant/scim/v1/Groups/A\"",
            RelativeGroupMember,
            ScimIdentityResourceTypes.Group,
            evaluator: evaluator);

        // Assert
        Assert.True(matched);
    }

    [Theory]
    [InlineData("https://example.test/tenant/scim/v2/Groups/a")]
    [InlineData("https://example.test/another/scim/v1/Groups/A")]
    public void Bind_ReferenceWithOtherIdCaseOrOutsideTheServiceRoot_DoesNotMatch(
        string reference
    )
    {
        // Arrange
        var evaluator = new ScimFilterEvaluator(serviceBase: new Uri("https://example.test/tenant/scim/v2/"));

        // Act
        var matched = Evaluate(
            "members.$ref eq \"" + reference + "\"",
            RelativeGroupMember,
            ScimIdentityResourceTypes.Group,
            evaluator: evaluator);

        // Assert
        Assert.False(matched);
    }

    [Fact]
    public void Bind_ReferenceInsideAVersionShapedServiceRoot_Matches()
    {
        // Arrange
        var evaluator = new ScimFilterEvaluator(serviceBase: s_versionShapedRoot);

        // Act
        var matched = Evaluate(
            "members.$ref eq \"" + InsideVersionShapedRoot + "\"",
            RelativeGroupMember,
            ScimIdentityResourceTypes.Group,
            evaluator: evaluator);

        // Assert
        Assert.True(matched);
    }

    [Fact]
    public void Bind_ReferenceUnderAnotherVersionShapedPrefix_DoesNotMatch()
    {
        // Arrange
        var evaluator = new ScimFilterEvaluator(serviceBase: s_versionShapedRoot);

        // Act
        var matched = Evaluate(
            "members.$ref eq \"" + OutsideVersionShapedRoot + "\"",
            RelativeGroupMember,
            ScimIdentityResourceTypes.Group,
            evaluator: evaluator);

        // Assert
        Assert.False(matched);
    }

    [Fact]
    public void GetAssignedKey_ReferenceInsideAVersionShapedServiceRoot_ReturnsTheReference()
    {
        // Arrange
        var references = new ScimReferenceComparison(s_versionShapedRoot, [ScimIdentityResourceTypes.Group]);

        // Act
        var key = references.GetAssignedKey(InsideVersionShapedRoot, s_memberReference);

        // Assert
        Assert.Equal(InsideVersionShapedRoot, key);
    }

    [Fact]
    public void GetAssignedKey_ReferenceUnderAnotherVersionShapedPrefix_ThrowsScimProtocolException()
    {
        // Arrange
        var references = new ScimReferenceComparison(s_versionShapedRoot, [ScimIdentityResourceTypes.Group]);

        // Act
        var error = Record.Exception(() => references.GetAssignedKey(OutsideVersionShapedRoot, s_memberReference));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
    }

    [Fact]
    public void Resolve_ReferenceInsideAVersionShapedServiceRoot_ReturnsTypeAndId()
    {
        // Arrange
        var scope = new ScimProvisioningScope("tenant", "source", "admin", serviceBase: s_versionShapedRoot);

        // Act
        var target = ScimMembershipTarget.Resolve(scope, InsideVersionShapedRoot);

        // Assert
        Assert.Equal(("Group", "A"), target);
    }

    [Fact]
    public void Resolve_ReferenceUnderAnotherVersionShapedPrefix_ThrowsScimProtocolException()
    {
        // Arrange
        var scope = new ScimProvisioningScope("tenant", "source", "admin", serviceBase: s_versionShapedRoot);

        // Act
        var error = Record.Exception(() => ScimMembershipTarget.Resolve(scope, OutsideVersionShapedRoot));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
    }

    [Theory]
    [InlineData("Issued/1", "Badge", "https://example.test/scim/Issued/1")]
    [InlineData("Requested/1", "badge", "https://example.test/scim/Requested/1")]
    public void GetAssignedKey_ReferenceToTheDeclaredOfTwoCaseDistinctTypes_ReturnsItsKey(
        string reference,
        string declaredType,
        string expected
    )
    {
        // Arrange
        var references = CaseDistinctBadges();
        var field = new ScimAttributeDefinition("target", ScimAttributeType.Reference, referenceTypes: [declaredType]);

        // Act
        var key = references.GetAssignedKey(reference, field);

        // Assert
        Assert.Equal(expected, key);
    }

    [Theory]
    [InlineData("Requested/1", "Badge")]
    [InlineData("Issued/1", "badge")]
    public void GetAssignedKey_ReferenceToTheOtherOfTwoCaseDistinctTypes_ThrowsScimProtocolException(
        string reference,
        string declaredType
    )
    {
        // Arrange
        var references = CaseDistinctBadges();
        var field = new ScimAttributeDefinition("target", ScimAttributeType.Reference, referenceTypes: [declaredType]);

        // Act
        var error = Record.Exception(() => references.GetAssignedKey(reference, field));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ProvisioningScopeConstructor_ReferenceTypesWithEquivalentRoutes_ThrowsArgumentException(
        bool aliasFirst
    )
    {
        // Arrange
        var types = EquivalentRoutes(aliasFirst);

        // Act
        var error = Record.Exception(()
            => new ScimProvisioningScope("tenant", "source", "admin", referenceTypes: types));

        // Assert
        var argument = Assert.IsType<ArgumentException>(error);
        Assert.Equal("referenceTypes", argument.ParamName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReferenceComparisonConstructor_ResourceTypesWithEquivalentRoutes_ThrowsArgumentException(
        bool aliasFirst
    )
    {
        // Arrange
        var types = EquivalentRoutes(aliasFirst);

        // Act
        var error = Record.Exception(() => new ScimReferenceComparison(null, types));

        // Assert
        var argument = Assert.IsType<ArgumentException>(error);
        Assert.Equal("resourceTypes", argument.ParamName);
    }

    [Fact]
    public void GetAssignedKey_VersionAliasWithOtherEscapeCase_ReturnsTheKeyOfTheUnversionedReference()
    {
        // Arrange
        var references = EscapedCollection();

        // Act
        var canonical = references.GetAssignedKey("https://example.test/scim/Users%3APeople/A", s_memberReference);
        var alias = references.GetAssignedKey("https://example.test/scim/v1/Users%3aPeople/A", s_memberReference);

        // Assert
        Assert.Equal(canonical, alias);
    }

    [Theory]
    [InlineData("https://@example.test/scim/Users%3APeople/A")]
    [InlineData("https://example.test/scim/Users:People/A")]
    public void GetAssignedKey_ReferenceWithEmptyUserInfoOrUnescapedReservedCharacter_ThrowsScimProtocolException(
        string reference
    )
    {
        // Arrange
        var references = EscapedCollection();

        // Act
        var error = Record.Exception(() => references.GetAssignedKey(reference, s_memberReference));

        // Assert
        Assert.IsType<ScimProtocolException>(error);
    }

    [Fact]
    public void GetAssignedKey_IdContainingAnAtSign_KeepsTheId()
    {
        // Arrange
        var references = EscapedCollection();

        // Act
        var key = references.GetAssignedKey("https://example.test/scim/Users%3APeople/a@b", s_memberReference);

        // Assert
        Assert.EndsWith("/Users%3APeople/a@b", key, StringComparison.Ordinal);
    }

    [Fact]
    public void Bind_ReferenceAliasToAnUndeclaredEndpoint_DoesNotMatch()
    {
        // Arrange
        var evaluator = new ScimFilterEvaluator(serviceBase: new Uri("https://example.test/scim/v2/"));

        // Act
        var matched = Evaluate(
            "members.$ref eq \"https://example.test/scim/Else/A\"",
            """{"members":[{"$ref":"https://example.test/scim/v1/Else/A"}]}""",
            ScimIdentityResourceTypes.Group,
            evaluator: evaluator);

        // Assert
        Assert.False(matched);
    }

    [Fact]
    public void Bind_AbsoluteReferenceLiteralWithoutAServiceRoot_ThrowsInvalidOperationException()
    {
        // Act
        var error = Record.Exception(() => Evaluate(
            "members.$ref eq \"https://example.test/scim/v2/Groups/A\"",
            "{}",
            ScimIdentityResourceTypes.Group));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
    }

    private static ScimReferenceComparison CaseDistinctBadges()
    {
        var upper = new ScimResourceTypeDefinition("Badge", "/Issued", ScimIdentitySchemas.User);
        var lower = new ScimResourceTypeDefinition("badge", "/Requested", ScimIdentitySchemas.User);
        var catalog = new ScimResourceCatalog([upper, lower]);

        return new ScimReferenceComparison(new Uri("https://example.test/scim/"), catalog.ResourceTypes);
    }

    private static ScimResourceTypeDefinition[] EquivalentRoutes(
        bool aliasFirst
    )
    {
        var users = ScimIdentityResourceTypes.User;
        var alias = new ScimResourceTypeDefinition("Worker", "/%55sers", users.BaseSchema);

        return aliasFirst
            ? [alias, users]
            : [users, alias];
    }

    private static ScimReferenceComparison EscapedCollection()
    {
        var users = new ScimResourceTypeDefinition(
            "User",
            "/%55sers%3aPeople",
            ScimIdentityResourceTypes.User.BaseSchema);

        return new ScimReferenceComparison(
            new Uri("https://example.test/scim/v2/"),
            [users, ScimIdentityResourceTypes.Group]);
    }

    [Theory]
    [InlineData("https://example.test/a%2fb", "https://example.test/a%2Fb")]
    [InlineData("https://example.test:443/%7Ea", "https://example.test/~a")]
    [InlineData("urn:EXAMPLE:a%2cb", "urn:example:a%2Cb")]
    public void GetKey_EquivalentSpellings_ReturnsTheSameKey(
        string left,
        string right
    )
    {
        // Arrange
        var references = new ScimReferenceComparison(null, null);
        var profile = ProfileUrl();

        // Act
        var key = references.GetKey(left, profile);

        // Assert
        Assert.Equal(references.GetKey(right, profile), key);
    }

    [Fact]
    public void GetKey_UrnWithAnEscapedUnreservedCharacter_DiffersFromTheDecodedUrn()
    {
        // Arrange
        var references = new ScimReferenceComparison(null, null);
        var profile = ProfileUrl();

        // Act
        var key = references.GetKey("urn:example:%7Ea", profile);

        // Assert
        Assert.NotEqual(references.GetKey("urn:example:~a", profile), key);
    }

    private static ScimAttributeDefinition ProfileUrl()
        => ScimIdentityResourceTypes.User.BaseSchema.Attributes.Single(a => a.Name == "profileUrl");
}
