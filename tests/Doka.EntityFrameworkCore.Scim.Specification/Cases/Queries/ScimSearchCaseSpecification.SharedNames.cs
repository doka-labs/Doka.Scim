namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Searches on one attribute name that the base schema and an extension both define.</summary>
public abstract partial class ScimSearchCaseSpecification<TServer>
{
    private const string BadgeUrn = ScimSearchCaseValues.BadgeLab.Urn;
    private const string BadgeExtensionUrn = ScimSearchCaseValues.BadgeLab.ExtensionUrn;

    [Theory]
    [DatabaseLines("label eq \"alpha\"", 0)]
    [DatabaseLines(BadgeUrn + ":label eq \"alpha\"", 0)]
    [DatabaseLines(BadgeExtensionUrn + ":label eq \"alpha\"", 1)]
    public async Task SearchAsync_FilterOnANameOfTwoSchemas_ComparesOnlyTheAddressedSchema(
        int databaseLevel,
        int efLevel,
        string filter,
        int expected
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var ids = await CreateBadgesAsync(lab);

        // Act
        var page = await lab.FindAsync(BadgeRequest() with { Filter = Parse(filter) });

        // Assert
        Assert.Equal(
            ids[expected],
            Assert.Single(page.Resources)
                .Id);
    }

    [Theory]
    [DatabaseLines("label", false)]
    [DatabaseLines(BadgeExtensionUrn + ":label", true)]
    public async Task SearchAsync_SortOnANameOfTwoSchemas_OrdersByTheAddressedSchema(
        int databaseLevel,
        int efLevel,
        string sortBy,
        bool reversed
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var ids = await CreateBadgesAsync(lab);

        // Act
        var page = await lab.FindAsync(BadgeRequest() with { SortBy = sortBy });

        // Assert
        Assert.Equal(
            reversed
                ? ids.Reverse()
                : ids,
            page.Resources.Select(resource => resource.Id));
    }

    private static ScimIdentitySearchRequest BadgeRequest() => new(
        ScimSearchCaseValues.BadgeLab.Scope,
        ScimSearchCaseValues.BadgeLab.Type,
        null,
        null,
        false,
        1,
        10,
        true,
        null,
        (_, _) => true,
        null,
        CanReadSchema: _ => true);

    /// <summary>Creates two badges whose base and extension labels are swapped.</summary>
    private static async Task<string[]> CreateBadgesAsync(
        SearchLab lab
    )
    {
        List<string> ids = [];
        foreach (var (label, extended) in new[] { ("alpha", "omega"), ("omega", "alpha") })
        {
            var input = ScimResourceInputValidator.Parse(
                JsonSerializer.SerializeToUtf8Bytes(
                    new Dictionary<string, object>
                    {
                        ["schemas"] = new[] { BadgeUrn, BadgeExtensionUrn },
                        ["label"] = label,
                        [BadgeExtensionUrn] = new { label = extended },
                    }),
                ScimSearchCaseValues.BadgeLab.Type);

            var created = await lab.Store.CreateAsync(
                ScimSearchCaseValues.BadgeLab.Scope,
                ScimSearchCaseValues.BadgeLab.Type,
                input,
                lab.Token);

            ids.Add(TypedLab.IdOf(created));
        }

        return ids.ToArray();
    }
}
