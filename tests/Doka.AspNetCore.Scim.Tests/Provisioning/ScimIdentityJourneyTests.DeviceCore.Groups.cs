namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string GroupedDeviceBody =
        """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:Device"],"active":false,"groups":["""
        + """{"value":"client-group"}]}""";

    private const string GroupedEndpointAppBody = """{"schemas":["urn:ietf:params:scim:schemas:core:2.0:"""
        + """EndpointApp"],"applicationType":"telemetry","applicationName":"Collector","groups":["""
        + """{"value":"client-group"}]}""";

    private static readonly (string MemberType, string Collection, string Body)[] s_groupedDeviceKinds =
    [
        ("Device", "Devices", GroupedDeviceBody),
        ("EndpointApp", "EndpointApps", GroupedEndpointAppBody),
    ];

    private static readonly string[] s_deviceGroupKinds = ["direct", "indirect"];
    private static readonly string[] s_deviceGroupFields = ["value", "display", "type", "$ref"];

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string, string, string> GroupedDeviceKinds => new(s_groupedDeviceKinds);

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string, string> GroupedDeviceBodies => new(
        s_groupedDeviceKinds.Select(device => (device.Collection, device.Body)));

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string, string, string, string> GroupedDeviceLinks => new(
        s_groupedDeviceKinds.SelectMany(device
            => s_deviceGroupKinds.Select(kind => (device.MemberType, device.Collection, device.Body, kind))));

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string, string, string, string, string> GroupedDeviceLinkFilters => new(
        s_groupedDeviceKinds.SelectMany(device => s_deviceGroupKinds.SelectMany(kind
            => s_deviceGroupFields.Select(subAttribute
                => (device.MemberType, device.Collection, device.Body, kind, subAttribute)))));

    [Theory]
    [MemberData(nameof(GroupedDeviceBodies))]
    public async Task PostDeviceResource_ClientSuppliedGroups_IgnoresTheReadOnlyGroups(
        string collection,
        string body
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            "/scim/v2/" + collection,
            DeviceActor,
            body,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var device = await ReadAsync(created, cancellationToken);
        Assert.False(device.RootElement.TryGetProperty("groups", out _));
    }

    [Theory]
    [MemberData(nameof(GroupedDeviceBodies))]
    public async Task PostGroup_DeviceMemberTypedAsUser_Returns400(
        string collection,
        string body
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, _) = await CreateDeviceResourceAsync("/scim/v2/" + collection, body, cancellationToken);

        // Act
        using var membership = await SendAsync(
            HttpMethod.Post,
            "Groups",
            DeviceActor,
            GroupInput("Sensors", id, "User"),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, membership.StatusCode);
    }

    [Theory]
    [MemberData(nameof(GroupedDeviceKinds))]
    public async Task PostGroup_DeviceMemberWithItsStoredType_StoresTheMember(
        string memberType,
        string collection,
        string body
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, _) = await CreateDeviceResourceAsync("/scim/v2/" + collection, body, cancellationToken);

        // Act
        using var membership = await SendAsync(
            HttpMethod.Post,
            "Groups",
            DeviceActor,
            GroupInput("Sensors", id, memberType),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, membership.StatusCode);
        using var group = await ReadAsync(membership, cancellationToken);
        var member = Assert.Single(
            group
                .RootElement
                .GetProperty("members")
                .EnumerateArray());

        Assert.Equal(
            memberType,
            member
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            id,
            member
                .GetProperty("value")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(GroupedDeviceLinks))]
    public async Task GetDeviceResource_NestedGroups_ListsTheDirectAndIndirectGroupWithDisplayAndRef(
        string memberType,
        string collection,
        string body,
        string kind
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var nested = await NestDeviceInGroupsAsync(memberType, collection, body, cancellationToken);
        var (groupId, name) = nested.Link(kind);

        // Act
        using var read = await SendAsync(HttpMethod.Get, nested.Path, DeviceActor, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var stored = await ReadAsync(read, cancellationToken);
        var links = stored
            .RootElement
            .GetProperty("groups")
            .EnumerateArray()
            .ToDictionary(row => Assert.IsType<string>(
                row
                    .GetProperty("type")
                    .GetString(),
                exactMatch: false));

        Assert.Equal(2, links.Count);
        var link = links[kind];
        Assert.Equal(
            groupId,
            link
                .GetProperty("value")
                .GetString());

        Assert.Equal(
            name,
            link
                .GetProperty("display")
                .GetString());

        Assert.Equal(
            "https://test.example/scim/v2/Groups/" + groupId,
            link
                .GetProperty("$ref")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(GroupedDeviceLinkFilters))]
    public async Task GetDeviceResources_GroupsSubAttributeFilter_FindsTheDeviceAndProjectsOnlyThatSubAttribute(
        string memberType,
        string collection,
        string body,
        string kind,
        string field
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var nested = await NestDeviceInGroupsAsync(memberType, collection, body, cancellationToken);
        var (groupId, name) = nested.Link(kind);
        var value = field switch
        {
            "value" => groupId,
            "display" => name,
            "type" => kind,
            _ => "https://test.example/scim/v2/Groups/" + groupId,
        };

        var filter = "groups." + field + " eq " + JsonSerializer.Serialize(value);
        var query = "?startIndex=1&attributes=groups." + field + "&filter=" + Uri.EscapeDataString(filter);

        // Act
        using var response = await SendAsync(
            HttpMethod.Get,
            "/scim/v2/" + collection + query,
            DeviceActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var page = await ReadAsync(response, cancellationToken);
        var hit = Assert.Single(
            page
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(
            nested.Id,
            hit
                .GetProperty("id")
                .GetString());

        var projected = hit
            .GetProperty("groups")
            .EnumerateArray()
            .ToArray();

        Assert.Contains(
            projected,
            item => item
                    .GetProperty(field)
                    .GetString()
                == value);

        Assert.All(
            projected,
            item => Assert.Equal(
                field,
                Assert.Single(item.EnumerateObject())
                    .Name));
    }

    [Theory]
    [MemberData(nameof(GroupedDeviceKinds))]
    public async Task GetDeviceResources_GroupValueFilterInAnotherCase_FindsNoResource(
        string memberType,
        string collection,
        string body
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var nested = await NestDeviceInGroupsAsync(memberType, collection, body, cancellationToken);
        var otherCase = string.Concat(
            nested.InnerId.Select(letter => char.IsUpper(letter)
                ? char.ToLowerInvariant(letter)
                : char.ToUpperInvariant(letter)));

        Assert.NotEqual(nested.InnerId, otherCase);
        var filter = "groups.value eq " + JsonSerializer.Serialize(otherCase);

        // Act
        using var response = await SendAsync(
            HttpMethod.Get,
            "/scim/v2/" + collection + "?startIndex=1&filter=" + Uri.EscapeDataString(filter),
            DeviceActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var page = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            0,
            page
                .RootElement
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Theory]
    [MemberData(nameof(GroupedDeviceKinds))]
    public async Task DeleteOuterGroup_NestedDevice_LeavesOnlyTheDirectGroup(
        string memberType,
        string collection,
        string body
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var nested = await NestDeviceInGroupsAsync(memberType, collection, body, cancellationToken);

        // Act
        using var removed = await SendAsync(
            HttpMethod.Delete,
            "Groups/" + nested.OuterId,
            DeviceActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        using var current = await SendAsync(HttpMethod.Get, nested.Path, DeviceActor, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
        using var after = await ReadAsync(current, cancellationToken);
        var remaining = Assert.Single(
            after
                .RootElement
                .GetProperty("groups")
                .EnumerateArray());

        Assert.Equal(
            nested.InnerId,
            remaining
                .GetProperty("value")
                .GetString());

        Assert.Equal(
            "direct",
            remaining
                .GetProperty("type")
                .GetString());
    }

    private static string GroupInput(
        string displayName,
        string memberId,
        string memberType
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = new[] { ScimIdentitySchemas.Group.Id },
            displayName,
            members = new[]
            {
                new
                {
                    value = memberId,
                    type = memberType,
                },
            },
        });

    private async Task<NestedDevice> NestDeviceInGroupsAsync(
        string memberType,
        string collection,
        string body,
        CancellationToken cancellationToken
    )
    {
        var path = "/scim/v2/" + collection;
        var (id, _) = await CreateDeviceResourceAsync(path, body, cancellationToken);
        var (innerId, _) = await CreateDeviceResourceAsync(
            "Groups",
            GroupInput("Sensors", id, memberType),
            cancellationToken);

        var (outerId, _) = await CreateDeviceResourceAsync(
            "Groups",
            GroupInput("Building", innerId, "Group"),
            cancellationToken);

        return new NestedDevice(id, path + "/" + id, innerId, outerId);
    }

    private sealed record NestedDevice(
        string Id,
        string Path,
        string InnerId,
        string OuterId
    )
    {
        internal (string GroupId, string Name) Link(
            string kind
        ) => kind == "direct"
            ? (InnerId, "Sensors")
            : (OuterId, "Building");
    }
}
