namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string NegatedMemberDisplayFilter = "members[not (display pr)]";

    private static readonly ScimResourceTypeDefinition s_employee = MembershipType(
        "Employee",
        "/inventory/Staff",
        ScimIdentitySchemas.User,
        "groups",
        ["Site"]);

    private static readonly ScimResourceTypeDefinition s_site = MembershipType(
        "Site",
        "/inventory/Sites",
        ScimIdentitySchemas.Group,
        "members",
        ["Employee", "Site"]);

    private static ScimResourceTypeDefinition MembershipType(
        string name,
        string endpoint,
        ScimSchemaDefinition schema,
        string field,
        string[] targets
    )
    {
        ScimAttributeDefinition Configure(
            ScimAttributeDefinition attribute
        )
        {
            if (attribute.Name != field)
            {
                return attribute;
            }

            var children = attribute.SubAttributes.Select(child => child.Name == "$ref"
                ? new ScimAttributeDefinition(
                    child.Name,
                    child.Type,
                    caseExact: child.CaseExact,
                    mutability: child.Mutability,
                    description: child.Description,
                    referenceTypes: targets)
                : child);

            return new ScimAttributeDefinition(
                attribute.Name,
                attribute.Type,
                multiValued: attribute.MultiValued,
                mutability: attribute.Mutability,
                description: attribute.Description,
                subAttributes: children);
        }

        return new ScimResourceTypeDefinition(
            name,
            endpoint,
            new ScimSchemaDefinition(schema.Id, schema.Name, schema.Attributes.Select(Configure), schema.Description));
    }

    [Fact]
    public async Task GetGroups_SortedByMemberDisplayWithHiddenReferences_SortsOnlyByVisibleDisplays()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateConcealedMembershipGroupsAsync(cancellationToken);
        App.Services.GetRequiredService<Access>()
            .HideMemberReferences = true;

        // Act
        using var sorted = await SendAsync(
            HttpMethod.Get,
            "Groups?sortBy=members.display&count=1",
            "cache",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, sorted.StatusCode);
        using var page = await ReadAsync(sorted, cancellationToken);
        var group = Assert.Single(
            page
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(
            "A",
            group
                .GetProperty("displayName")
                .GetString());

        var member = Assert.Single(
            group
                .GetProperty("members")
                .EnumerateArray());

        Assert.Equal(
            "Alpha",
            member
                .GetProperty("display")
                .GetString());
    }

    [Theory]
    [InlineData(true, "")]
    [InlineData(false, "A")]
    public async Task GetGroups_NegatedMemberDisplayFilter_IgnoresConcealedMembers(
        bool hideReferences,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateConcealedMembershipGroupsAsync(cancellationToken);
        App.Services.GetRequiredService<Access>()
            .HideMemberReferences = hideReferences;

        // Act
        using var response = await SendAsync(
            HttpMethod.Get,
            "Groups?filter=" + Uri.EscapeDataString(NegatedMemberDisplayFilter),
            "cache",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var matches = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            expected.Split(' ', StringSplitOptions.RemoveEmptyEntries),
            matches
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray()
                .Select(group => group
                    .GetProperty("displayName")
                    .GetString())
                .ToArray());
    }

    private async Task CreateConcealedMembershipGroupsAsync(
        CancellationToken cancellationToken
    )
    {
        const string actor = "cache";
        var first = await CreateUserAsync(actor, "one", cancellationToken);
        var second = await CreateUserAsync(actor, "two", cancellationToken);
        var schema = ScimIdentitySchemas.Group.Id;
        await CreateResourceAsync(
            "Groups",
            $$"""{"schemas":["{{schema}}"],"displayName":"A","members":[{"$ref":"Users/{{first}}"},"""
            + $$"""{"value":"{{second}}","display":"Alpha"}]}""",
            actor,
            cancellationToken);

        await CreateResourceAsync(
            "Groups",
            $$"""{"schemas":["{{schema}}"],"displayName":"B","members":[{"value":"{{first}}","display":"Bravo"}]}""",
            actor,
            cancellationToken);
    }
}
