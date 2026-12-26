namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private static readonly (string Original, string Equivalent, string Distinct)[] s_internationalNames =
    [
        ("Fu\u00dfball", "fu\u00dfball", "fussball"),
        ("\u03a3", "\u03c3", "\u03c2"),
        ($"\uff21{(char)0x0308}", "\u00e4", "a"),
    ];

    private static readonly bool[] s_searchEquivalentName = [true, false];

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string, string> EquivalentInternationalNames => new(
        s_internationalNames.Select(names => (names.Original, names.Equivalent)));

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string, string> DistinctInternationalNames => new(
        s_internationalNames.Select(names => (names.Original, names.Distinct)));

    // WHY: The theory rows keep their explicit projection instead of a spread.
    // ReSharper disable once UseCollectionExpression
    public static TheoryData<string, string, string, bool> InternationalNameSearches => new(
        s_internationalNames.SelectMany(names
            => s_searchEquivalentName.Select(equivalent
                => (names.Original, names.Equivalent, names.Distinct, equivalent))));

    // WHY: RFC 8265 section 3.1 refuses an empty name, a name with an outer space and a control character.
    [Theory]
    [InlineData("")]
    [InlineData(" ada")]
    [InlineData("ada ")]
    [InlineData("a\u0007da")]
    public async Task PostUser_NameThePreparationRefuses_Returns400InvalidValue(
        string name
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var refused = await SendAsync(
            HttpMethod.Post,
            "Users",
            "cache",
            InternationalUser(name),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        using var error = await ReadAsync(refused, cancellationToken);
        Assert.Equal(
            "invalidValue",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(EquivalentInternationalNames))]
    public async Task PostUser_EquivalentInternationalName_Returns409Uniqueness(
        string original,
        string equivalent
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await CreateResourceAsync("Users", InternationalUser(original), "cache", cancellationToken);

        // Act
        using var duplicate = await SendAsync(
            HttpMethod.Post,
            "Users",
            "cache",
            InternationalUser(equivalent),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        using var conflict = await ReadAsync(duplicate, cancellationToken);
        Assert.Equal(
            "uniqueness",
            conflict
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(DistinctInternationalNames))]
    public async Task PostUser_DistinctInternationalName_CreatesASecondUser(
        string original,
        string distinct
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (firstId, _) = await CreateResourceAsync("Users", InternationalUser(original), "cache", cancellationToken);

        // Act
        using var second = await SendAsync(
            HttpMethod.Post,
            "Users",
            "cache",
            InternationalUser(distinct),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
        using var secondReceipt = await ReadAsync(second, cancellationToken);
        Assert.NotEqual(
            firstId,
            secondReceipt
                .RootElement
                .GetProperty("id")
                .GetString());
    }

    [Theory]
    [MemberData(nameof(InternationalNameSearches))]
    public async Task GetUsers_InternationalNameFilter_MatchesByTheCreationComparison(
        string original,
        string equivalent,
        string distinct,
        bool searchEquivalent
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (firstId, _) = await CreateResourceAsync("Users", InternationalUser(original), "cache", cancellationToken);
        var (secondId, _) = await CreateResourceAsync("Users", InternationalUser(distinct), "cache", cancellationToken);
        var (candidate, id, spelling) = searchEquivalent
            ? (equivalent, firstId, original)
            : (distinct, secondId, distinct);

        var filter = "userName eq " + JsonSerializer.Serialize(candidate);

        // Act
        using var search = await SendAsync(
            HttpMethod.Get,
            "Users?startIndex=1&filter=" + Uri.EscapeDataString(filter),
            "cache",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, search.StatusCode);
        using var result = await ReadAsync(search, cancellationToken);
        Assert.Equal(
            1,
            result
                .RootElement
                .GetProperty("totalResults")
                .GetInt32());

        var hit = Assert.Single(
            result
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(
            id,
            hit
                .GetProperty("id")
                .GetString());

        Assert.Equal(
            spelling,
            hit
                .GetProperty("userName")
                .GetString());
    }

    private static string InternationalUser(
        string name
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = new[] { ScimIdentitySchemas.User.Id },
            userName = name,
        });
}
