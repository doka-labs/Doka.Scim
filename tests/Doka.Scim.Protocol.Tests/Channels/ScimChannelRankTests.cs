using Doka.Scim.Protocol.Channels;

namespace Doka.Scim.Protocol.Tests.Channels;

public sealed class ScimChannelRankTests
{
    private const ScimChannelOperations Writes = ScimChannelOperations.Patch;

    [Fact]
    public void Compile_TwoWritersOfAFieldWithoutRanks_ReportsTheField()
    {
        // Arrange
        var scim = Writer("scim", ["title"]);
        var file = Writer("file", ["title"]);

        // Act
        var errors = ScimChannelTesting.Errors(scim, file);

        // Assert
        var error = Assert.Single(errors);
        Assert.Equal(
            "Channels 'scim' and 'file' of tenant 'default' both write field 'title' of resource type 'User'; each "
            + "of them needs a rank.",
            error);
    }

    [Fact]
    public void Compile_TwoWritersOfAFieldAndOnlyOneRank_ReportsTheField()
    {
        // Arrange
        var scim = Writer("scim", ["title"], ("title", 2));
        var file = Writer("file", ["title"]);

        // Act
        var errors = ScimChannelTesting.Errors(scim, file);

        // Assert
        Assert.Single(errors);
    }

    [Fact]
    public void Compile_TwoWritersWithEqualRanks_Starts()
    {
        // Arrange
        var scim = Writer("scim", ["title"], ("title", 1));
        var file = Writer("file", ["title"], ("title", 1));

        // Act
        var errors = ScimChannelTesting.Errors(scim, file);

        // Assert
        Assert.Empty(errors);
    }

    [Fact]
    public void Compile_OneWriterOfAFieldWithoutARank_Starts()
    {
        // Arrange
        var scim = Writer("scim", ["title"]);
        var file = Writer("file", ["nickName"]);

        // Act
        var errors = ScimChannelTesting.Errors(scim, file);

        // Assert
        Assert.Empty(errors);
    }

    [Fact]
    public void Compile_WritersOfOneFieldInDifferentTenants_Starts()
    {
        // Arrange
        var scim = Writer("scim", ["title"]);
        var file = Writer("file", ["title"]);

        // Act
        var errors = ScimChannelTesting.Errors(scim, InTenant(file, "other"));

        // Assert
        Assert.Empty(errors);
    }

    [Theory]
    [InlineData("name", "name.givenName", "name.givenName")]
    [InlineData("emails", "emails[type eq \"work\"]", "emails[type eq \"work\"]")]
    [InlineData(
        ScimSchemaUris.EnterpriseUser + ":manager",
        ScimSchemaUris.EnterpriseUser + ":manager.value",
        ScimSchemaUris.EnterpriseUser + ":manager.value")]
    public void Compile_WholeAttributeAndAFinerFieldWithoutRanks_ReportsTheFinerField(
        string whole,
        string finer,
        string reported
    )
    {
        // Arrange
        var scim = Writer("scim", [whole]);
        var file = Writer("file", [finer]);

        // Act
        var errors = ScimChannelTesting.Errors(scim, file);

        // Assert
        var error = Assert.Single(errors);
        Assert.Contains($"both write field '{reported}' of resource type 'User'", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Compile_RankOfAWholeAttributeReachesTheFinerFieldOfAnotherWriter_Starts()
    {
        // Arrange
        var scim = Writer("scim", ["name"], ("name", 2));
        var file = Writer("file", ["name.givenName"], ("name.givenName", 1));

        // Act
        var errors = ScimChannelTesting.Errors(scim, file);

        // Assert
        Assert.Empty(errors);
    }

    [Fact]
    public void Compile_DifferentTypeValuesOfOneAttribute_Starts()
    {
        // Arrange
        var scim = Writer("scim", ["emails[type eq \"work\"]"]);
        var file = Writer("file", ["emails[type eq \"home\"]"]);

        // Act
        var errors = ScimChannelTesting.Errors(scim, file);

        // Assert
        Assert.Empty(errors);
    }

    [Fact]
    public void Compile_ChannelIdLongerThanTheStoreKeeps_ReportsTheId()
    {
        // Arrange
        var id = new string('c', 129);

        // Act
        var errors = ScimChannelTesting.Errors(Writer(id, ["title"]));

        // Assert
        var error = Assert.Single(errors);
        Assert.Equal($"Channel id '{id}' is longer than 128 characters.", error);
    }

    [Fact]
    public void Grant_RankOfAPathItDoesNotWrite_IsRejected()
    {
        // Act
        var failure = Record.Exception(() => new ScimChannelResourceGrant(
            ScimResourceTypeNames.User,
            ["title"],
            ["title"],
            new Dictionary<string, int>(StringComparer.Ordinal) { ["nickName"] = 1 }));

        // Assert
        Assert.IsType<ArgumentException>(failure);
    }

    [Theory]
    [InlineData("name.givenName", 2)]
    [InlineData("name.familyName", 5)]
    [InlineData("emails[type eq \"work\"]", 3)]
    [InlineData("emails[type eq \"home\"]", 4)]
    [InlineData("emails", 4)]
    [InlineData("title", null)]
    public void Rank_ConfiguredRanks_ServesTheFinestRankOfTheField(
        string field,
        int? expected
    )
    {
        // Arrange
        var channel = Writer(
            "scim",
            ["name", "name.givenName", "emails", "emails[type eq \"work\"]", "title"],
            ("name", 5),
            ("name.givenName", 2),
            ("emails", 4),
            ("emails[type eq \"work\"]", 3));

        var fields = ScimChannelTesting.Fields("default", channel);

        // Act
        var rank = fields.Rank("scim", ScimIdentityResourceTypes.User, ScimIdentitySchemas.User.Id, field);

        // Assert
        Assert.Equal(expected, rank);
    }

    [Theory]
    [InlineData("emails[type eq \"work\"]", true)]
    [InlineData("emails[type eq \"home\"]", false)]
    [InlineData("emails", false)]
    [InlineData("name.givenName", true)]
    [InlineData("name.familyName", false)]
    public void CanRead_GrantOfOneTypeValueAndOneSubAttribute_ServesOnlyThoseFields(
        string field,
        bool expected
    )
    {
        // Arrange
        var channel = ScimChannelTesting.Channel(
            "scim",
            ScimChannelOperations.Read,
            new ScimChannelResourceGrant(ScimResourceTypeNames.User, ["emails[type eq \"work\"]", "name.givenName"]));

        var fields = ScimChannelTesting.Fields("default", channel);

        // Act
        var readable = fields.CanRead("scim", ScimIdentityResourceTypes.User, ScimIdentitySchemas.User.Id, field);

        // Assert
        Assert.Equal(expected, readable);
    }

    [Fact]
    public void Channels_TwoTenants_ListsOnlyTheChannelsOfTheTenant()
    {
        // Arrange
        var scim = Writer("scim", ["title"]);
        var file = InTenant(Writer("file", ["title"]), "other");

        // Act
        var fields = ScimChannelTesting.Fields("other", scim, file);

        // Assert
        Assert.Equal(["file"], fields.Channels);
    }

    private static ScimChannel Writer(
        string id,
        string[] write,
        params (string Path, int Rank)[] ranks
    ) => ScimChannelTesting.Channel(
        id,
        Writes,
        new ScimChannelResourceGrant(
            ScimResourceTypeNames.User,
            null,
            write,
            ranks.ToDictionary(rank => rank.Path, rank => rank.Rank, StringComparer.Ordinal)));

    private static ScimChannel InTenant(
        ScimChannel channel,
        string tenant
    ) => new(channel.Id, channel.Kind, channel.Operations, channel.CallerMatches, channel.Grants)
    {
        TenantId = tenant,
    };
}
