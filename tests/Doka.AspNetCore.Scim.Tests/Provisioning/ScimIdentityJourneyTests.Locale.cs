namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string PrivateUseLocalePatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","path":"locale",
        "value":"x-private"}]}
        """;

    private const string IrregularLocalePatch = """
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace","path":"locale",
        "value":"i-klingon"},{"op":"replace","path":"addresses","value":[{"country":"DEU"}]}]}
        """;

    private const string UnknownTimezoneUser = """
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"international",
        "timezone":"Europe/Not A Zone"}
        """;

    [Theory]
    [InlineData("preferredLanguage", "Accept-Language")]
    [InlineData("locale", "BCP 47")]
    [InlineData("timezone", "IANA")]
    [InlineData("addresses.country", "alpha-2")]
    public async Task GetUserSchema_InternationalAttribute_NamesItsStandardInTheDescription(
        string path,
        string standard
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var names = path.Split('.');

        // Act
        using var discovery = await SendAsync(
            HttpMethod.Get,
            "/features/Schemas/" + ScimIdentitySchemas.User.Id,
            "source-a",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, discovery.StatusCode);
        using var schema = await ReadAsync(discovery, cancellationToken);
        var attribute = FindSchemaAttribute(schema.RootElement, names[0]);
        var descriptor = names.Length == 1
            ? attribute
            : attribute
                .GetProperty("subAttributes")
                .EnumerateArray()
                .Single(field => field
                    .GetProperty("name")
                    .ValueEquals(names[1]));

        Assert.Contains(
            standard,
            descriptor
                .GetProperty("description")
                .GetString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task PatchUser_PrivateUseLocale_Returns200()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var uri = await CreateInternationalUserAsync(cancellationToken);

        // Act
        using var accepted = await SendAsync(
            HttpMethod.Patch,
            uri,
            "source-a",
            PrivateUseLocalePatch,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
    }

    [Fact]
    public async Task PatchUser_IrregularLocaleWithAThreeLetterCountry_Returns400InvalidValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var uri = await CreateInternationalUserAsync(cancellationToken);

        // Act
        using var denied = await SendAsync(HttpMethod.Patch, uri, "source-a", IrregularLocalePatch, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, denied.StatusCode);
        using var error = await ReadAsync(denied, cancellationToken);
        Assert.Equal(
            "invalidValue",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    [Fact]
    public async Task PutUser_UnknownTimezone_Returns400()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var uri = await CreateInternationalUserAsync(cancellationToken);

        // Act
        using var invalidPut = await SendAsync(HttpMethod.Put, uri, "source-a", UnknownTimezoneUser, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, invalidPut.StatusCode);
    }

    // WHY: Rollback contract: the refused patch and the refused replacement must leave every international value as
    // stored after the accepted private-use locale, with the country kept in its canonical upper case.
    [Fact]
    public async Task WriteUser_InvalidInternationalValues_KeepTheStoredValues()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var uri = await CreateInternationalUserAsync(cancellationToken);
        using var accepted = await SendAsync(
            HttpMethod.Patch,
            uri,
            "source-a",
            PrivateUseLocalePatch,
            cancellationToken);

        // Act
        using var denied = await SendAsync(HttpMethod.Patch, uri, "source-a", IrregularLocalePatch, cancellationToken);
        using var invalidPut = await SendAsync(HttpMethod.Put, uri, "source-a", UnknownTimezoneUser, cancellationToken);

        // Assert
        using var response = await SendAsync(HttpMethod.Get, uri, "source-a", cancellationToken);
        using var read = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            "x-private",
            read
                .RootElement
                .GetProperty("locale")
                .GetString());

        Assert.Equal(
            "US/Eastern",
            read
                .RootElement
                .GetProperty("timezone")
                .GetString());

        Assert.Equal(
            "da, en-gb;q=0.8, *;q=0.1",
            read
                .RootElement
                .GetProperty("preferredLanguage")
                .GetString());

        Assert.Equal(
            "DE",
            read
                .RootElement
                .GetProperty("addresses")[0]
                .GetProperty("country")
                .GetString());
    }

    private async Task<string> CreateInternationalUserAsync(
        CancellationToken cancellationToken
    )
    {
        var (id, _) = await CreateResourceAsync(
            "Users",
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"international",
            "preferredLanguage":"da, en-gb;q=0.8, *;q=0.1","locale":"zh_Hant_TW","timezone":"US/Eastern",
            "addresses":[{"country":"de"}]}
            """,
            "source-a",
            cancellationToken);

        return "Users/" + id;
    }
}
