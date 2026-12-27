using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Importing;
using Microsoft.Extensions.DependencyInjection;

namespace Doka.Scim.Protocol.Tests.Importing;

public sealed class ScimFileChannelDefinitionTests
{
    private static ScimImportMap UserMap(
        params string[] attributes
    ) => new(
        ScimIdentityResourceTypes.User,
        attributes
            .Select(attribute => new ScimImportField([attribute], new ScimFilterPath(null, attribute, null)))
            .ToArray());

    private static ScimImportMap GroupMap(
        params string[] attributes
    ) => new(
        ScimIdentityResourceTypes.Group,
        attributes
            .Select(attribute => new ScimImportField([attribute], new ScimFilterPath(null, attribute, null)))
            .ToArray());

    [Fact]
    public void CreateResource_GroupMap_ReturnsTheMappedDisplayName()
    {
        // Arrange
        var map = GroupMap("displayName");

        // Act
        var resource = map.CreateResource(JsonSerializer.SerializeToElement(new { displayName = "Staff" }), false);

        // Assert
        Assert.Equal(
            "Staff",
            resource["displayName"]
                ?.GetValue<string>());
    }

    [Fact]
    public void MapConstructor_GroupMembers_ThrowsArgumentExceptionNamingFields()
    {
        // Act
        var error = Record.Exception(() => GroupMap("displayName", "members"));

        // Assert
        Assert.Equal(
            "fields",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(-0.1)]
    [InlineData(double.NaN)]
    public void ChannelConstructor_FieldRemovalShareOutsideItsRange_ThrowsNamingTheShare(
        double share
    )
    {
        // Act
        var error = Record.Exception(() => new ScimFileChannel(
            "file",
            new ScimFileResource(UserMap("locale"), ["number"]),
            ScimSourceRemoval.Deactivate,
            maximumFieldRemovalShare: share));

        // Assert
        Assert.Equal(
            "maximumFieldRemovalShare",
            Assert.IsType<ArgumentOutOfRangeException>(error)
                .ParamName);
    }

    [Fact]
    public void ChannelConstructor_NegativeFieldSafeguardMinimum_ThrowsNamingTheMinimum()
    {
        // Act
        var error = Record.Exception(() => new ScimFileChannel(
            "file",
            new ScimFileResource(UserMap("locale"), ["number"]),
            ScimSourceRemoval.Deactivate,
            fieldSafeguardMinimum: -1));

        // Assert
        Assert.Equal(
            "fieldSafeguardMinimum",
            Assert.IsType<ArgumentOutOfRangeException>(error)
                .ParamName);
    }

    [Fact]
    public void ReleaseConstructor_NoRemoval_ThrowsNamingTheRemovals()
    {
        // Act
        var error = Record.Exception(() => new ScimFieldRemovalRelease("digest", []));

        // Assert
        Assert.Equal(
            "removals",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }

    [Fact]
    public void ResourceConstructor_MapThatSetsExternalId_ThrowsArgumentExceptionNamingTheMap()
    {
        // Act
        var error = Record.Exception(() => new ScimFileResource(UserMap("userName", "externalId"), ["key"]));

        // Assert
        Assert.Equal(
            "map",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }

    [Fact]
    public void ResourceConstructor_MapWithoutExternalId_KeysTheRecordsByExternalId()
    {
        // Act
        var resource = new ScimFileResource(UserMap("userName"), ["key"]);

        // Assert
        Assert.Equal(new ScimFilterPath(null, "externalId", null), resource.KeyAttribute);
        Assert.True(resource.Key.IsExternalId(resource.Type));
        Assert.Empty(resource.MemberKeysField);
    }

    [Fact]
    public void ResourceConstructor_ExtensionKeyAttribute_ResolvesItsQualifiedPath()
    {
        // Arrange
        var enterprise = ScimIdentitySchemas.EnterpriseUser.Id;

        // Act
        var resource = new ScimFileResource(
            UserMap("title"),
            ["number"],
            new ScimFilterPath(enterprise, "employeeNumber", null));

        // Assert
        Assert.Equal(enterprise + ":employeeNumber", resource.Key.Path);
        Assert.False(resource.Key.IsExternalId(resource.Type));
    }

    [Theory]
    [InlineData("emails")]
    [InlineData("id")]
    [InlineData("active")]
    public void ResourceConstructor_KeyThatIsNoWritableSingleText_ThrowsArgumentExceptionNamingTheKey(
        string attribute
    )
    {
        // Act
        var error = Record.Exception(() => new ScimFileResource(
            UserMap("userName"),
            ["key"],
            new ScimFilterPath(null, attribute, null)));

        // Assert
        Assert.Equal(
            "keyAttribute",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }

    [Fact]
    public void ResourceConstructor_UserFormatWithMemberKeys_ThrowsArgumentExceptionNamingTheField()
    {
        // Act
        var error = Record.Exception(() => new ScimFileResource(UserMap("userName"), ["key"], null, ["members"]));

        // Assert
        Assert.Equal(
            "memberKeysField",
            Assert.IsType<ArgumentException>(error)
                .ParamName);
    }

    [Fact]
    public void ChannelConstructor_FormatsOfSwappedTypes_ThrowsArgumentException()
    {
        // Arrange
        var users = new ScimFileResource(UserMap("userName"), ["key"]);
        var groups = new ScimFileResource(GroupMap("displayName"), ["id"]);

        // Act
        var swappedUsers = Record.Exception(() => new ScimFileChannel("file", groups, ScimSourceRemoval.Delete));

        var swappedGroups = Record.Exception(() => new ScimFileChannel("file", users, ScimSourceRemoval.Delete, users));

        // Assert
        Assert.Equal(
            "users",
            Assert.IsType<ArgumentException>(swappedUsers)
                .ParamName);

        Assert.Equal(
            "groups",
            Assert.IsType<ArgumentException>(swappedGroups)
                .ParamName);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(-0.1)]
    [InlineData(1.5)]
    [InlineData(double.NaN)]
    public void ChannelConstructor_ShareOutsideZeroToOne_ThrowsArgumentOutOfRangeException(
        double share
    )
    {
        // Act
        var error = Record.Exception(() => new ScimFileChannel(
            "file",
            new ScimFileResource(UserMap("userName"), ["key"]),
            ScimSourceRemoval.Delete,
            maximumRemovalShare: share));

        // Assert
        Assert.IsType<ArgumentOutOfRangeException>(error);
    }

    [Fact]
    public void ChannelConstructor_UserRecordsOnly_HasTheOktaSafeguard()
    {
        // Act
        var channel = new ScimFileChannel(
            "file",
            new ScimFileResource(UserMap("userName"), ["key"]),
            ScimSourceRemoval.Deactivate);

        // Assert
        Assert.Null(channel.Groups);
        Assert.Equal(0.2, channel.MaximumRemovalShare);
        Assert.Equal(100, channel.SafeguardMinimum);
    }

    [Fact]
    public void ReadJsonArray_ArrayOfRecords_NumbersThePositionsFromOne()
    {
        // Act
        var rows = ScimSourceRow.ReadJsonArray("""[{"id":"a"},{"id":"b"}]"""u8.ToArray());

        // Assert
        Assert.Equal([1L, 2L], rows.Select(row => row.Position));
        Assert.Equal(
            "b",
            rows[1]
                .Fields
                .GetProperty("id")
                .GetString());
    }

    [Theory]
    [InlineData("""{"id":"a"}""")]
    [InlineData("""[{"id":"a","id":"b"}]""")]
    public void ReadJsonArray_ObjectOrDuplicateProperty_ThrowsScimProtocolException(
        string json
    )
    {
        // Act
        var error = Record.Exception(() => ScimSourceRow.ReadJsonArray(Encoding.UTF8.GetBytes(json)));

        // Assert
        Assert.Equal(
            400,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    [Fact]
    public void RunId_LongerThanTheJournalKeeps_IsRefused()
    {
        // Arrange
        var admission = new ScimLocalAdmission(new ScimAdmissionOptions(), TimeProvider.System);
        using var services = new ServiceCollection().BuildServiceProvider();

        // Act
        var error = HostError(services, admission, new string('r', ScimFileRunHost.MaximumRunIdLength + 1));

        // Assert
        Assert.IsType<ArgumentException>(error);
    }

    private static Exception? HostError(
        IServiceProvider services,
        ScimLocalAdmission admission,
        string runId
    ) => Record.Exception(() => new ScimFileRunHost(
        new ClaimsPrincipal(),
        services,
        ScimResourceCatalog.Standard,
        admission) { RunId = runId });
}
