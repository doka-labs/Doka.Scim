namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string LookupAddress = "test.user@okta.local";

    [Theory]
    [InlineData(ScimCompatibilityProfile.Entra, "userName eq \"test.user@okta.local\"")]
    [InlineData(ScimCompatibilityProfile.Entra, "emails.value eq \"test.user@okta.local\"")]
    [InlineData(ScimCompatibilityProfile.Entra, "emails[type eq \"work\" and value eq \"test.user@okta.local\"]")]
    [InlineData(ScimCompatibilityProfile.Entra, "emails[type eq \"work\"].value eq \"test.user@okta.local\"")]
    [InlineData(ScimCompatibilityProfile.Okta, "userName eq \"test.user@okta.local\"")]
    [InlineData(ScimCompatibilityProfile.Okta, "emails eq \"test.user@okta.local\"")]
    public async Task ListUsers_AddressLookupOnAClientConnection_FindsTheUser(
        ScimCompatibilityProfile profile,
        string filter
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await UseProfileAsync(profile, cancellationToken);
        await CreateLookupUserAsync(cancellationToken);

        // Act
        using var response = await LookUpAsync(filter, cancellationToken);

        // Assert
        RequireOutcome(HttpStatusCode.OK, response.StatusCode);
        using var page = await ReadAsync(response, cancellationToken);
        var user = Assert.Single(
            page
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(
            LookupAddress,
            user
                .GetProperty("userName")
                .GetString());
    }

    [Theory]
    [InlineData(ScimCompatibilityProfile.Entra)]
    [InlineData(ScimCompatibilityProfile.Okta)]
    public async Task ListUsers_LookupOfAnUnknownAddressOnAClientConnection_ReturnsAnEmptyList(
        ScimCompatibilityProfile profile
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await UseProfileAsync(profile, cancellationToken);

        // Act
        using var response = await LookUpAsync("userName eq \"nobody@okta.local\"", cancellationToken);

        // Assert
        RequireOutcome(HttpStatusCode.OK, response.StatusCode);
        using var page = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            0,
            page
                .RootElement
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Theory]
    [InlineData(ScimCompatibilityProfile.Default, "userName eq \"test.user@okta.local\"")]
    [InlineData(ScimCompatibilityProfile.Default, "emails.value eq \"test.user@okta.local\"")]
    [InlineData(ScimCompatibilityProfile.Entra, "userName sw \"test.user@okta\"")]
    [InlineData(ScimCompatibilityProfile.Entra, "emails.display eq \"Test User\"")]
    [InlineData(ScimCompatibilityProfile.Entra, "phoneNumbers[type eq \"work\"].value eq \"+12015550123\"")]
    [InlineData(ScimCompatibilityProfile.Entra, "name.familyName eq \"User\"")]
    [InlineData(ScimCompatibilityProfile.Okta, "emails.value co \"okta.local\"")]
    [InlineData(ScimCompatibilityProfile.Okta, "phoneNumbers.value eq \"+12015550123\"")]
    [InlineData(ScimCompatibilityProfile.Okta, "userName eq \"test.user@okta.local\" and name.givenName eq \"Test\"")]
    public async Task ListUsers_PersonalDataBeyondTheClientLookup_Returns403Sensitive(
        ScimCompatibilityProfile profile,
        string filter
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await UseProfileAsync(profile, cancellationToken);

        // Act
        using var response = await LookUpAsync(filter, cancellationToken);

        // Assert
        RequireOutcome(HttpStatusCode.Forbidden, response.StatusCode);
        using var error = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            "sensitive",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    [Theory]
    [InlineData(ScimCompatibilityProfile.Entra)]
    [InlineData(ScimCompatibilityProfile.Okta)]
    public async Task ListUsers_ClientLookupTheHostRestricts_Returns403Sensitive(
        ScimCompatibilityProfile profile
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await UseProfileAsync(profile, cancellationToken);
        App.Services.GetRequiredService<Access>()
            .RestrictsUriFilter = (path, _) => path.Attribute == "userName";

        // Act
        using var response = await LookUpAsync($"userName eq \"{LookupAddress}\"", cancellationToken);

        // Assert
        RequireOutcome(HttpStatusCode.Forbidden, response.StatusCode);
        using var error = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            "sensitive",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    [Fact]
    public async Task ListUsers_EntraEmailLookupOfAnotherType_ReturnsAnEmptyList()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await UseProfileAsync(ScimCompatibilityProfile.Entra, cancellationToken);
        await CreateLookupUserAsync(cancellationToken);

        // Act
        using var response = await LookUpAsync(
            $"emails[type eq \"home\"].value eq \"{LookupAddress}\"",
            cancellationToken);

        // Assert
        RequireOutcome(HttpStatusCode.OK, response.StatusCode);
        using var page = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            0,
            page
                .RootElement
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Theory]
    [InlineData(ScimCompatibilityProfile.Default)]
    [InlineData(ScimCompatibilityProfile.Okta)]
    public async Task ListUsers_ComparisonAfterAValuePathWithoutTheEntraProfile_Returns400InvalidFilter(
        ScimCompatibilityProfile profile
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await UseProfileAsync(profile, cancellationToken);

        // Act
        using var response = await LookUpAsync(
            $"emails[type eq \"work\"].value eq \"{LookupAddress}\"",
            cancellationToken);

        // Assert
        RequireOutcome(HttpStatusCode.BadRequest, response.StatusCode);
        using var error = await ReadAsync(response, cancellationToken);
        Assert.Equal(
            "invalidFilter",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    // WHY: startIndex and count are part of the lookup Okta documents.
    private Task<HttpResponseMessage> LookUpAsync(
        string filter,
        CancellationToken cancellationToken
    ) => SendAsync(
        HttpMethod.Get,
        "/lifecycle/Users?filter=" + Uri.EscapeDataString(filter) + "&startIndex=1&count=100",
        "source-a",
        null,
        cancellationToken);

    private async Task CreateLookupUserAsync(
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            "/lifecycle/Users",
            "source-a",
            $$"""
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"{{LookupAddress}}",
             "emails":[{"value":"{{LookupAddress}}","type":"work"}]}
            """,
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
    }
}
