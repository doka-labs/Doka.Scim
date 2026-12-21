using System.Text.Json;
using Doka.Scim.Protocol.Events;
using Doka.Scim.Protocol.Projection;
using Doka.Scim.Protocol.Provisioning;

namespace Doka.Scim.Protocol.Tests.Events;

public sealed partial class ScimPublicationDisclosureTests
{
    [Fact]
    public void Full_CreateWithIdentityGrantedToTheRecipient_IntersectsRecipientAndSubscriptionGrants()
    {
        // Arrange
        var (state, change, recipient) = CreatedUser(true);
        var projection = SubscriptionWithoutNickName();

        // Act
        var full = state.Full(change, recipient, projection, _ => true);

        // Assert
        Assert.NotNull(full);
        Assert.Equal(
            "visible",
            full["userName"]
                ?.GetValue<string>());

        Assert.False(full.ContainsKey("displayName"));
        Assert.False(full.ContainsKey("nickName"));
    }

    [Fact]
    public void Full_CreateWithIdentityWithheldFromTheRecipient_ReturnsNull()
    {
        // Arrange
        var (state, change, recipient) = CreatedUser(false);
        var projection = SubscriptionWithoutNickName();

        // Act
        var full = state.Full(change, recipient, projection, _ => true);

        // Assert
        Assert.Null(full);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Full_CreateWithOneRelatedIdGranted_ReturnsOnlyTheReleasedRelation(
        bool isGroup
    )
    {
        // Arrange
        var type = RelationType(isGroup);
        var state = new ScimPublicationState(null, RelationSnapshot(isGroup), [], []);
        var recipient = RelationRecipient(true);
        var change = RelationChange(type);

        // Act
        var full = state.Full(change, recipient, OpenProjection(type), _ => true);

        // Assert
        Assert.NotNull(full);
        var released = Assert.Single(
            Assert
                .IsType<JsonNode>(full[RelationField(isGroup)], exactMatch: false)
                .AsArray());

        Assert.Equal(
            "released",
            Assert
                .IsType<JsonNode>(
                    Assert
                        .IsType<JsonNode>(released, exactMatch: false)["value"],
                    exactMatch: false)
                .GetValue<string>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Full_CreateWithNoRelatedIdGranted_OmitsTheRelation(
        bool isGroup
    )
    {
        // Arrange
        var type = RelationType(isGroup);
        var state = new ScimPublicationState(null, RelationSnapshot(isGroup), [], []);
        var recipient = RelationRecipient(false);
        var change = RelationChange(type);

        // Act
        var full = state.Full(change, recipient, OpenProjection(type), _ => true);

        // Assert
        Assert.NotNull(full);
        Assert.False(full.ContainsKey(RelationField(isGroup)));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void Project_RelatedIdsInNonCanonicalAttributeNames_ReturnsTheResourceOfTheFullCreate(
        bool isGroup,
        bool allowOne
    )
    {
        // Arrange
        var type = RelationType(isGroup);
        var snapshot = RelationSnapshot(isGroup);
        var recipient = RelationRecipient(allowOne);
        var full = Representable(
            new ScimPublicationState(null, snapshot, [], []).Full(
                RelationChange(type),
                recipient,
                OpenProjection(type),
                _ => true));

        // Act
        var view = ScimGrantedSnapshot.Project(snapshot, recipient, type);

        // Assert
        Assert.True(JsonElement.DeepEquals(view.Resource, JsonSerializer.SerializeToElement(full)));
    }

    [Fact]
    public void Project_MembershipWithoutValueRelease_ReturnsOnlyTheDisplayOfTheReleasedMember()
    {
        // Arrange
        var type = ScimIdentityResourceTypes.Group;
        var scope = DisplayOnlyGrant();
        var snapshot = TwoMembers();

        // Act
        var view = ScimGrantedSnapshot.Project(snapshot, scope, type);

        // Assert
        var member = Assert.Single(
            view
                .Resource
                .GetProperty("members")
                .EnumerateArray());

        Assert.Equal(
            "One",
            Assert
                .Single(member.EnumerateObject())
                .Value
                .GetString());
    }

    [Fact]
    public void Project_DisplayOnlyViewUnderAnEqualRelationshipGrant_ReturnsTheSameView()
    {
        // Arrange
        var type = ScimIdentityResourceTypes.Group;
        var view = ScimGrantedSnapshot.Project(TwoMembers(), DisplayOnlyGrant(), type);
        var equalGrant = EqualGrant();

        // Act
        var reprojected = ScimGrantedSnapshot.Project(view, equalGrant, type);

        // Assert
        Assert.True(JsonElement.DeepEquals(view.Resource, reprojected.Resource));
    }

    [Theory]
    [InlineData("tenant")]
    [InlineData("source")]
    [InlineData("actor")]
    [InlineData("relatedIds")]
    [InlineData("readPolicy")]
    public void Project_DisplayOnlyViewUnderAnotherGrant_WithholdsTheMembers(
        string difference
    )
    {
        // Arrange
        var type = ScimIdentityResourceTypes.Group;
        var view = ScimGrantedSnapshot.Project(TwoMembers(), DisplayOnlyGrant(), type);
        var other = OtherGrant(difference);

        // Act
        var reprojected = ScimGrantedSnapshot.Project(view, other, type);

        // Assert
        Assert.False(reprojected.Resource.TryGetProperty("members", out _));
    }

    [Theory]
    [InlineData("""{"members":[],"MEMBERS":[{"value":"withheld"}]}""")]
    [InlineData("""{"members":[{"value":"released","VALUE":"withheld"}]}""")]
    [InlineData("""{"members":[{"value":null,"VALUE":"released"}]}""")]
    [InlineData("""{"members":[{"$ref":null,"$REF":"Users/released"}]}""")]
    [InlineData("""{"members":[{"value":"released","Type":null,"TYPE":"User"}]}""")]
    public void Full_CreateWithAmbiguousMembershipIdentity_RejectsWithInvalidValue(
        string packet
    )
    {
        // Arrange
        var type = ScimIdentityResourceTypes.Group;
        var resource = JsonSerializer.Deserialize<JsonElement>(packet.Insert(1, "\"id\":\"subject\","));
        var state = new ScimPublicationState(null, new ScimResourceSnapshot(resource, 1), [], []);
        var recipient = new ScimProvisioningScope("tenant", "source", "consumer", relatedIds: ["released"]);
        var change = RelationChange(type);

        // Act
        var error = Record.Exception(() => state.Full(change, recipient, OpenProjection(type), _ => true));

        // Assert
        var failure = Assert.IsType<ScimProtocolException>(error);
        Assert.Equal("invalidValue", failure.ScimType);
    }

    [Fact]
    public void Restrict_MembersPartlyOutsideTheGrant_PreservesMemberOrderAndRetainedNodes()
    {
        // Arrange
        var resource = Assert.IsType<JsonObject>(JsonObject.Create(MixedMembers()), exactMatch: false);
        var members = Assert
            .IsType<JsonNode>(resource["MEMBERS"], exactMatch: false)
            .AsArray();

        var first = members[0];
        var removed = members[2];
        var second = members[3];
        var third = members[4];

        // Act
        ScimMembershipTarget.Restrict(resource, ScimIdentityResourceTypes.Group, ThreeMemberGrant());

        // Assert
        Assert.Equal(3, members.Count);
        Assert.Same(first, members[0]);
        Assert.Same(second, members[1]);
        Assert.Same(third, members[2]);
        Assert.Null(
            Assert.IsType<JsonNode>(removed, exactMatch: false)
                .Parent);
    }

    [Fact]
    public void ReadDocument_MembersPartlyOutsideTheGrant_EqualsTheRestrictedDocument()
    {
        // Arrange
        var type = ScimIdentityResourceTypes.Group;
        var payload = MixedMembers();
        var scope = ThreeMemberGrant();
        var resource = Assert.IsType<JsonObject>(JsonObject.Create(payload), exactMatch: false);
        ScimMembershipTarget.Restrict(resource, type, scope);

        // Act
        var document = ScimGrantedSnapshot.ReadDocument(new ScimResourceSnapshot(payload, 1), scope, type);

        // Assert
        Assert.True(JsonNode.DeepEquals(resource, document));
    }

    private static (ScimPublicationState State, ScimPublicationChange Change, ScimProvisioningScope Recipient)
        CreatedUser(
            bool allowIdentity
        )
    {
        var type = ScimIdentityResourceTypes.User;
        var source = new ScimProvisioningScope("tenant", "source", "writer");
        var recipient = new ScimProvisioningScope(
            "tenant",
            "source",
            "consumer",
            canRead: (_, field) => field != "displayName" && (allowIdentity || field != "id"));

        var resource = JsonSerializer.SerializeToElement(
            new
            {
                schemas = new[] { type.BaseSchema.Id },
                id = "1",
                userName = "visible",
                displayName = "recipient-private",
                nickName = "subscription-private",
            });

        var state = new ScimPublicationState(null, new ScimResourceSnapshot(resource, 1), [], []);

        return (state, Change(source, type, "1", "POST", "operation", 1), recipient);
    }

    private static ScimResourceProjection SubscriptionWithoutNickName() => new(
        ScimIdentityResourceTypes.User,
        _ => true,
        (_, field) => field != "nickName");

    private static ScimResourceTypeDefinition RelationType(
        bool isGroup
    ) => isGroup
        ? ScimIdentityResourceTypes.Group
        : ScimIdentityResourceTypes.User;

    private static string RelationField(
        bool isGroup
    ) => isGroup
        ? "members"
        : "groups";

    private static ScimResourceSnapshot RelationSnapshot(
        bool isGroup
    )
    {
        var schema = RelationType(isGroup)
            .BaseSchema.Id;

        var field = RelationField(isGroup);
        var packet = $$"""
            {"schemas":["{{schema}}"],"id":"subject","{{field.ToUpperInvariant()}}":[
              {"VALUE":"withheld"},{"VALUE":"released"}]}
            """;

        return new ScimResourceSnapshot(JsonSerializer.Deserialize<JsonElement>(packet), 1);
    }

    private static ScimProvisioningScope RelationRecipient(
        bool allowOne
    ) => new(
        "tenant",
        "source",
        "consumer",
        relatedIds: allowOne
            ? ["released"]
            : []);

    private static ScimPublicationChange RelationChange(
        ScimResourceTypeDefinition type
    ) => Change(new ScimProvisioningScope("tenant", "source", "writer"), type, "subject", "POST", "operation", 1);

    private static ScimProvisioningScope DisplayOnlyGrant() => new ScimProvisioningScope(
        "tenant",
        "source",
        "consumer",
        relatedIds: ["released"]).WithReadPolicy((_, path) => path != "members.value");

    private static ScimProvisioningScope EqualGrant() => new("tenant", "source", "consumer", relatedIds: ["released"]);

    private static ScimProvisioningScope OtherGrant(
        string difference
    ) => difference switch
    {
        "tenant" => new ScimProvisioningScope("other", "source", "consumer", relatedIds: ["released"]),
        "source" => new ScimProvisioningScope("tenant", "other", "consumer", relatedIds: ["released"]),
        "actor" => new ScimProvisioningScope("tenant", "source", "other", relatedIds: ["released"]),
        "relatedIds" => new ScimProvisioningScope("tenant", "source", "consumer", relatedIds: []),
        "readPolicy" => EqualGrant()
            .WithReadPolicy((_, path) => path != "members.display"),
        _ => throw new ArgumentOutOfRangeException(nameof(difference), difference, null),
    };

    private static ScimResourceSnapshot TwoMembers() => new(
        JsonSerializer.SerializeToElement(
            new
            {
                schemas = new[] { ScimIdentityResourceTypes.Group.BaseSchema.Id },
                id = "group",
                members = new[]
                {
                    new
                    {
                        value = "released",
                        display = "One",
                    },
                    new
                    {
                        value = "hidden",
                        display = "Two",
                    },
                },
            }),
        7);

    private static JsonElement MixedMembers() => JsonSerializer.Deserialize<JsonElement>(
        """
        {"id":"group","MEMBERS":[{"value":"first"},null,{"$ref":"Users/hidden"},{"$ref":"Users/second"},
        {"value":"third"}]}
        """);

    private static ScimProvisioningScope ThreeMemberGrant() => new(
        "tenant",
        "source",
        "consumer",
        relatedIds: ["third", "first", "second"]);
}
