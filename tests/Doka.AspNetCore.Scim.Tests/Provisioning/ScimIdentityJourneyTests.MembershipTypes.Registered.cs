namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string InventoryPrefix = "/memberships/inventory/";
    private const string InventoryActor = "cache";
    private const string CoreUserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string CoreGroupSchema = "urn:ietf:params:scim:schemas:core:2.0:Group";

    public static TheoryData<string, string, string, int[]> SortedByMembershipDisplayRows => new()
    {
        { "Sites", "members.display", "", [0, 1] },
        { "Sites", "members.display", "&sortOrder=descending", [1, 0] },
        { "Staff", "groups.display", "", [0, 1] },
        { "Staff", "groups.display", "&sortOrder=descending", [1, 0] },
    };

    [Fact]
    public async Task GetEmployee_SiteMembership_LinksTheSiteThroughItsOwnEndpoint()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventory = await CreateInventoryAsync(cancellationToken);

        // Act
        using var loaded = await SendAsync(
            HttpMethod.Get,
            InventoryPrefix + "Staff/" + inventory.EmployeeId,
            InventoryActor,
            cancellationToken);

        // Assert
        using var affiliated = await ReadAsync(loaded, cancellationToken);
        var link = Assert.Single(
            affiliated
                .RootElement
                .GetProperty("groups")
                .EnumerateArray());

        Assert.Equal(
            inventory.SiteAddress,
            link
                .GetProperty("$ref")
                .GetString());

        Assert.Equal(
            "direct",
            link
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            inventory.SiteId,
            link
                .GetProperty("value")
                .GetString());
    }

    [Theory]
    [InlineData("Sites", "members.display", "Site", "members")]
    [InlineData("Staff", "groups.display", "Employee", "groups")]
    public async Task GetInventory_MembershipFilterSortedByDisplay_ReturnsTheRegisteredTypeAndReference(
        string collection,
        string sort,
        string expectedType,
        string memberField
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventory = await CreateInventoryAsync(cancellationToken);
        var (filter, reference) = collection == "Sites"
            ? ("members[type eq \"Employee\" and display eq \"Pat\"]", "inventory/Staff/" + inventory.EmployeeId)
            : ("groups.$ref eq " + JsonSerializer.Serialize(inventory.SiteAddress), inventory.SiteAddress);

        // Act
        using var response = await SendAsync(
            HttpMethod.Get,
            InventoryPrefix + collection + "?sortBy=" + sort + "&filter=" + Uri.EscapeDataString(filter),
            InventoryActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var document = await ReadAsync(response, cancellationToken);
        var result = Assert.Single(
            document
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(
            expectedType,
            result
                .GetProperty("meta")
                .GetProperty("resourceType")
                .GetString());

        Assert.Equal(
            reference,
            result
                .GetProperty(memberField)[0]
                .GetProperty("$ref")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(SortedByMembershipDisplayRows))]
    public async Task GetInventory_SortedByMembershipDisplay_OrdersByTheRelatedDisplay(
        string collection,
        string sort,
        string order,
        int[] positions
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventory = await CreateInventoryAsync(cancellationToken);
        string?[] ascending = collection == "Sites"
            ? [inventory.OtherSiteId, inventory.SiteId]
            : [inventory.OtherEmployeeId, inventory.EmployeeId];

        // Act
        using var response = await SendAsync(
            HttpMethod.Get,
            InventoryPrefix + collection + "?sortBy=" + sort + order,
            InventoryActor,
            cancellationToken);

        // Assert
        using var list = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            positions
                .Select(position => ascending[position])
                .ToArray(),
            list
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray()
                .Select(entry => entry
                    .GetProperty("id")
                    .GetString()));
    }

    [Fact]
    public async Task GetEmployee_RelatedSiteGranted_ReturnsTheSiteReference()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventory = await CreateInventoryAsync(cancellationToken);
        App.Services.GetRequiredService<Access>()
            .Related = [inventory.SiteId];

        // Act
        using var allowed = await SendAsync(
            HttpMethod.Get,
            InventoryPrefix + "Staff/" + inventory.EmployeeId,
            InventoryActor,
            cancellationToken);

        // Assert
        using var permitted = await ReadAsync(allowed, cancellationToken);
        Assert.Equal(
            inventory.SiteAddress,
            permitted
                .RootElement
                .GetProperty("groups")[0]
                .GetProperty("$ref")
                .GetString());
    }

    [Fact]
    public async Task GetEmployee_RelatedIdentitiesHidden_ReturnsOnlyTheDisplayInReadAndSearch()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventory = await CreateInventoryAsync(cancellationToken);
        HideRelatedIdentitiesOf(inventory.SiteId);

        // Act
        using var displayOnly = await SendAsync(
            HttpMethod.Get,
            InventoryPrefix + "Staff/" + inventory.EmployeeId,
            InventoryActor,
            cancellationToken);

        // Assert
        using var singleView = await ReadAsync(displayOnly, cancellationToken);
        var visibleGroup = singleView
            .RootElement
            .GetProperty("groups")[0];

        Assert.Equal(
            "display",
            Assert.Single(visibleGroup.EnumerateObject())
                .Name);

        using var searchDisplayOnly = await SendAsync(
            HttpMethod.Get,
            InventoryPrefix
            + "Staff?filter="
            + Uri.EscapeDataString("id eq " + JsonSerializer.Serialize(inventory.EmployeeId)),
            InventoryActor,
            cancellationToken);

        using var joined = await ReadAsync(searchDisplayOnly, cancellationToken);
        Assert.True(
            JsonElement.DeepEquals(
                visibleGroup,
                joined
                    .RootElement
                    .GetProperty("Resources")[0]
                    .GetProperty("groups")[0]));
    }

    [Fact]
    public async Task PostStaffSearch_FilterOnAHiddenGroupValue_FindsNothingWithout403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventory = await CreateInventoryAsync(cancellationToken);
        HideRelatedIdentitiesOf(inventory.SiteId);

        // Act
        using var inaccessibleFilter = await SendAsync(
            HttpMethod.Post,
            InventoryPrefix + "Staff/.search",
            InventoryActor,
            $$"""{"schemas":"""
            + $$"""["urn:ietf:params:scim:api:messages:2.0:SearchRequest"],"filter":"groups."""
            + $$"""value eq \"{{inventory.SiteId}}\"","count":0}""",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, inaccessibleFilter.StatusCode);
        using var page = await ReadAsync(inaccessibleFilter, cancellationToken);
        Assert.Equal(
            0,
            page
                .RootElement
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Fact]
    public async Task GetStaff_SortedByAHiddenGroupReference_IgnoresTheSortWithout403()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventory = await CreateInventoryAsync(cancellationToken);
        HideRelatedIdentitiesOf(inventory.SiteId);

        // Act
        using var inaccessibleSort = await SendAsync(
            HttpMethod.Get,
            InventoryPrefix + "Staff?sortBy=groups.$ref",
            InventoryActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, inaccessibleSort.StatusCode);
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task GetStaff_GroupsPresentFilter_CountsOnlyTheGrantedAffiliation(
        bool firstSiteWithHiddenIdentities,
        int counted
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventory = await CreateInventoryAsync(cancellationToken);
        string?[] employees = [inventory.OtherEmployeeId, inventory.EmployeeId];
        if (firstSiteWithHiddenIdentities)
        {
            HideRelatedIdentitiesOf(inventory.SiteId);
        }
        else
        {
            App.Services.GetRequiredService<Access>()
                .Related = [inventory.OtherSiteId];
        }

        // Act
        using var response = await SendAsync(
            HttpMethod.Get,
            InventoryPrefix + "Staff?startIndex=1&count=1&filter=" + Uri.EscapeDataString("groups pr"),
            InventoryActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var page = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            1,
            page
                .RootElement
                .GetProperty("totalResults")
                .GetInt32());

        Assert.Equal(
            employees[counted],
            Assert
                .Single(
                    page
                        .RootElement
                        .GetProperty("Resources")
                        .EnumerateArray())
                .GetProperty("id")
                .GetString());
    }

    [Fact]
    public async Task GetEmployee_SiteNotGranted_OmitsTheGroups()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventory = await CreateInventoryAsync(cancellationToken);
        App.Services.GetRequiredService<Access>()
            .Related = [inventory.OtherSiteId];

        // Act
        using var masked = await SendAsync(
            HttpMethod.Get,
            InventoryPrefix + "Staff/" + inventory.EmployeeId,
            InventoryActor,
            cancellationToken);

        // Assert
        using var projected = await ReadAsync(masked, cancellationToken);
        Assert.False(projected.RootElement.TryGetProperty("groups", out _));
    }

    [Fact]
    public async Task PatchSite_EmployeeMemberTypedAsUser_Returns400()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventory = await CreateInventoryAsync(cancellationToken);
        var uid = inventory.EmployeeId;

        // Act
        using var bad = await SendAsync(
            HttpMethod.Patch,
            InventoryPrefix + "Sites/" + inventory.SiteId,
            InventoryActor,
            $$"""{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
            + $$"""{"op":"replace","path":"members","value":["""
            + $$"""{"value":"{{uid}}","type":"User","$ref":"inventory/Staff/{{uid}}"}]}]}""",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task DeleteSite_EmployeeMember_RemovesTheEmployeesGroups()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventory = await CreateInventoryAsync(cancellationToken);

        // Act
        using var deleted = await SendAsync(
            HttpMethod.Delete,
            InventoryPrefix + "Sites/" + inventory.SiteId,
            InventoryActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        using var final = await SendAsync(
            HttpMethod.Get,
            InventoryPrefix + "Staff/" + inventory.EmployeeId,
            InventoryActor,
            cancellationToken);

        using var unlinked = await ReadAsync(final, cancellationToken);
        Assert.False(unlinked.RootElement.TryGetProperty("groups", out _));
    }

    [Fact]
    public async Task PostBulk_SiteWithAnEmployeeReference_CreatesTheSite()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventory = await CreateInventoryAsync(cancellationToken);
        var uid = inventory.EmployeeId;

        // Act
        using var bulk = await SendAsync(
            HttpMethod.Post,
            "/memberships/Bulk",
            "membership-bulk",
            $$$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[{"method":"POST",
            "path":"/inventory/Sites","bulkId":"new-site",
            "data":{"schemas":["{{{CoreGroupSchema}}}"],"displayName":"Bulk site","members":[{"type":"Employee",
            "$ref":"inventory/Staff/{{{uid}}}"}]}}]}
            """,
            cancellationToken);

        // Assert
        using var bulkResults = await ReadAsync(bulk, cancellationToken);
        Assert.Equal(
            "201",
            bulkResults
                .RootElement
                .GetProperty("Operations")[0]
                .GetProperty("status")
                .GetString());
    }

    [Fact]
    public async Task PostStandardGroup_RegisteredEmployeeAsMember_Returns400InvalidValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var inventory = await CreateInventoryAsync(cancellationToken);

        // Act
        using var rejected = await SendAsync(
            HttpMethod.Post,
            "/scim/v2/Groups",
            InventoryActor,
            $$"""{"schemas":["{{CoreGroupSchema}}"],"displayName":"Standard group","members":["""
            + $$"""{"value":"{{inventory.EmployeeId}}"}]}""",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        using var failure = await ReadAsync(rejected, cancellationToken);
        Assert.Equal(
            "invalidValue",
            failure
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    private void HideRelatedIdentitiesOf(
        string siteId
    )
    {
        var grant = App.Services.GetRequiredService<Access>();
        grant.Related = [siteId];
        grant.HideRelatedIdentities = true;
    }

    private async Task<Inventory> CreateInventoryAsync(
        CancellationToken cancellationToken
    )
    {
        var (uid, _) = await CreateResourceAsync(
            InventoryPrefix + "Staff",
            $$"""{"schemas":["{{CoreUserSchema}}"],"userName":"person"}""",
            InventoryActor,
            cancellationToken);

        var (gid, _) = await CreateResourceAsync(
            InventoryPrefix + "Sites",
            $$"""{"schemas":["{{CoreGroupSchema}}"],"displayName":"Office","members":["""
            + $$"""{"value":"{{uid}}","type":"Employee","$ref":"inventory/Staff/{{uid}}","display":"Pat"}]}""",
            InventoryActor,
            cancellationToken);

        var (otherId, _) = await CreateResourceAsync(
            InventoryPrefix + "Staff",
            $$"""{"schemas":["{{CoreUserSchema}}"],"userName":"another"}""",
            InventoryActor,
            cancellationToken);

        var (otherSite, _) = await CreateResourceAsync(
            InventoryPrefix + "Sites",
            $$"""{"schemas":["{{CoreGroupSchema}}"],"displayName":"Factory","members":["""
            + $$"""{"value":"{{otherId}}","type":"Employee","display":"Alex"}]}""",
            InventoryActor,
            cancellationToken);

        return new Inventory(uid, gid, "https://test.example/scim/v2/inventory/Sites/" + gid, otherId, otherSite);
    }

    private sealed record Inventory(
        string EmployeeId,
        string SiteId,
        string SiteAddress,
        string OtherEmployeeId,
        string OtherSiteId
    );
}
