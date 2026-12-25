namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Searches in which the read policy of single users decides or fails.</summary>
public abstract partial class ScimSearchCaseSpecification<TServer>
{
    [Theory]
    [DatabaseLines("displayName pr", "id")]
    [DatabaseLines("name.givenName pr or id pr", "id")]
    [DatabaseLines(null, "displayName")]
    public async Task SearchAsync_FieldDeniedForOneUser_FindsTheOtherUsers(
        int databaseLevel,
        int efLevel,
        string? filter,
        string sortBy
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var request = VariantOf(lab, filter, sortBy, (_, field) => field is not ("displayName" or "name"));

        // Act
        var page = await lab.FindAsync(request);

        // Assert
        Assert.DoesNotContain(lab.Id("dan"), page.Resources.Select(row => row.Id));
        Assert.Contains(lab.Id("alice"), page.Resources.Select(row => row.Id));
    }

    // WHY: A policy that fails with HTTP 403 has not decided anything about the field. The search must report it instead
    // of returning a page in which the user is missing without a trace. The policy fails only once, because a later
    // question of the same search would otherwise report the failure.
    [Theory]
    [DatabaseLines("displayName pr", "id")]
    [DatabaseLines(null, "displayName")]
    public async Task SearchAsync_ReadPolicyOfOneUserFailsWithForbidden_ReportsTheFailure(
        int databaseLevel,
        int efLevel,
        string? filter,
        string sortBy
    )
    {
        // Arrange
        await using var lab = await StartLabAsync(databaseLevel, efLevel);
        var failed = false;
        var request = VariantOf(
            lab,
            filter,
            sortBy,
            (_, field) => field == "displayName" && !failed && (failed = true)
                ? throw new ScimProtocolException(403, null, "The policy source refused the lookup.")
                : true);

        // Act
        var error = await Assert.ThrowsAsync<ScimProtocolException>(() => lab.FindAsync(request));

        // Assert
        Assert.Equal("The policy source refused the lookup.", error.Message);
    }

    private static ScimIdentitySearchRequest VariantOf(
        SearchLab lab,
        string? filter,
        string sortBy,
        Func<string, string, bool> canReadField
    ) => SearchLab.Request with
    {
        FieldVariants =
        [
            new ScimSearchFieldVariant(
                new HashSet<string>(StringComparer.Ordinal) { lab.Id("dan") },
                _ => true,
                canReadField,
                new string('d', 64)),
        ],
        Filter = filter is null
            ? null
            : Parse(filter),
        Count = 5,
        SortBy = sortBy,
    };
}
