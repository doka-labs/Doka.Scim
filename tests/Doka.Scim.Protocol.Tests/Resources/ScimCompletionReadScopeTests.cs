using Doka.Scim.Protocol.Provisioning;

namespace Doka.Scim.Protocol.Tests.Resources;

public sealed class ScimCompletionReadScopeTests
{
    private static readonly ScimResourceTypeDefinition s_type = ScimIdentityResourceTypes.User;

    [Fact]
    public void WithCompletionReadScope_WriterWithOwnPolicies_KeepsWriteAndMembershipPoliciesIndependent()
    {
        // Act
        var writer = Writer();

        // Assert
        Assert.True(writer.CanReadField(s_type.BaseSchema.Id, "active"));
        Assert.Equal(
            2,
            Assert.IsType<ImmutableHashSet<string>>(writer.RelatedIds, exactMatch: false)
                .Count);

        Assert.True(
            Assert
                .IsType<Func<string, bool>>(writer.EnrollmentFieldVisible, exactMatch: false)("clientToken"));

        Assert.False(writer.CanWriteField(s_type.BaseSchema.Id, "userName"));
    }

    [Fact]
    public void CompletionReadScope_ThreeGrants_IntersectsEnrollmentVisibilityRelatedIdsAndSchemas()
    {
        // Arrange
        var writer = Writer();

        // Act
        var completion = writer.CreateCompletionReadScope();

        // Assert
        Assert.False(
            Assert
                .IsType<Func<string, bool>>(completion.EnrollmentFieldVisible, exactMatch: false)("clientToken"));

        Assert.False(completion.EnrollmentFieldVisible("certificateInfo.subjectName"));
        Assert.False(completion.EnrollmentFieldVisible("certificateInfo.rootCA"));
        Assert.True(completion.EnrollmentFieldVisible("certificateInfo"));
        Assert.Equal(
            "linked",
            Assert.Single(Assert.IsType<ImmutableHashSet<string>>(completion.RelatedIds, exactMatch: false)));

        Assert.False(completion.CanReadSchema("hidden"));
    }

    [Theory]
    [InlineData("title")]
    [InlineData("active")]
    [InlineData("externalId")]
    public void CanReadField_PathDeniedByOneOfThreeGrants_ReturnsFalse(
        string path
    )
    {
        // Arrange
        var completion = Writer()
            .CreateCompletionReadScope();

        // Act
        var readable = completion.CanReadField(s_type.BaseSchema.Id, path);

        // Assert
        Assert.False(readable);
    }

    [Fact]
    public void CompletionReadScope_EveryGrantWithManagerAccess_ExposesManagerDisplayAccess()
    {
        // Arrange
        var writer = Writer();

        // Act
        var authorize = writer.CreateCompletionReadScope()
            .ManagerDisplayAccess;

        // Assert
        Assert.NotNull(authorize);
    }

    [Theory]
    [InlineData("denied-source")]
    [InlineData("denied-operation")]
    [InlineData("denied-feed")]
    public async Task ManagerDisplayAccess_ManagerDeniedByOneOfThreeGrants_ReturnsFalse(
        string denied
    )
    {
        // Arrange
        var completion = Writer()
            .CreateCompletionReadScope();

        // Act
        var allowed = await Authorize(completion, denied, TestContext.Current.CancellationToken);

        // Assert
        Assert.False(allowed);
    }

    [Fact]
    public async Task ManagerDisplayAccess_ManagerDeniedByNoGrant_ReturnsTrue()
    {
        // Arrange
        var completion = Writer()
            .CreateCompletionReadScope();

        // Act
        var allowed = await Authorize(completion, "unrelated-manager", TestContext.Current.CancellationToken);

        // Assert
        Assert.True(allowed);
    }

    [Fact]
    public void CompletionReadScope_SourceWithoutManagerAccess_HasNoManagerDisplayAccess()
    {
        // Arrange
        var source = new ScimProvisioningScope("tenant", "source", "actor");

        // Act
        var completion = source
            .WithCompletionReadScope(Grant(), Feed())
            .CreateCompletionReadScope();

        // Assert
        Assert.Null(completion.ManagerDisplayAccess);
    }

    [Theory]
    [InlineData("schemas")]
    [InlineData("id")]
    [InlineData("displayName")]
    public void CompletionReadScope_RecipientDeniesAManagerField_ExposesManagerDisplayAccess(
        string denied
    )
    {
        // Arrange
        var source = SourceAllowingEveryManager();
        var grant = new ScimProvisioningScope("tenant", "source", "actor").WithReadPolicy((_, path) => path != denied);

        // Act
        var manager = source
            .WithCompletionReadScope(grant)
            .CreateCompletionReadScope()
            .ManagerDisplayAccess;

        // Assert
        Assert.NotNull(manager);
    }

    [Theory]
    [InlineData("schemas")]
    [InlineData("id")]
    [InlineData("displayName")]
    public async Task ManagerDisplayAccess_RecipientDeniesAManagerField_ReturnsFalseWithoutAnAdditionalCallback(
        string denied
    )
    {
        // Arrange
        var source = SourceAllowingEveryManager();
        var grant = new ScimProvisioningScope("tenant", "source", "actor").WithReadPolicy((_, path) => path != denied);
        var completion = source
            .WithCompletionReadScope(grant)
            .CreateCompletionReadScope();

        // Act
        var allowed = await Authorize(completion, "target", TestContext.Current.CancellationToken);

        // Assert
        Assert.False(allowed);
    }

    private static ScimProvisioningScope SourceAllowingEveryManager()
        => new ScimProvisioningScope("tenant", "source", "actor").WithManagerDisplayAccess((_, _, _)
            => Task.FromResult(true));

    private static ScimProvisioningScope Grant() => new ScimProvisioningScope(
            "tenant",
            "source",
            "actor",
            relatedIds: ["linked", "OTHER"])
        .WithEnrollmentResponse(path => path != "certificateInfo.subjectName")
        .WithReadPolicy((_, path) => path != "externalId")
        .WithManagerDisplayAccess((_, id, _) => Task.FromResult(id != "denied-operation"));

    private static ScimProvisioningScope Feed() => new ScimProvisioningScope(
            "tenant",
            "source",
            "publisher",
            relatedIds: ["linked", "other"])
        .WithEnrollmentResponse(path => path != "clientToken")
        .WithReadPolicy((_, path) => path != "active")
        .WithManagerDisplayAccess((_, id, _) => Task.FromResult(id != "denied-feed"));

    private static ScimProvisioningScope Writer()
    {
        var source = new ScimProvisioningScope("tenant", "source", "actor", relatedIds: ["linked", "other"])
            .WithManagerDisplayAccess((_, id, _) => Task.FromResult(id != "denied-source"));

        return source
            .WithCompletionReadScope(Grant(), Feed())
            .WithServiceBase(new Uri("https://example.test/scim/"))
            .WithTransactionEvidence(new ScimTransactionEvidence())
            .WithEnrollmentResponse(path => path != "certificateInfo.rootCA")
            .WithWritePolicy((_, path) => path != "userName")
            .WithReadPolicy((_, path) => path != "title")
            .WithSchemaReadPolicy(schema => schema != "hidden")
            .WithEntraConnection("test");
    }

    private static Task<bool> Authorize(
        ScimProvisioningScope completion,
        string managerId,
        CancellationToken cancellationToken
    )
    {
        var authorize = completion.ManagerDisplayAccess
            ?? throw new InvalidOperationException("The completion scope carries no manager display access.");

        return authorize(s_type, managerId, cancellationToken);
    }
}
