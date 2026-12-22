namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string SentProfileUrl = "HTTPS://Profiles.EXAMPLE.com/Ada";
    private const string CanonicalProfileUrl = "https://profiles.example.com/Ada";

    [Theory]
    [InlineData(ScimCompatibilityProfile.Default, "POST", "work", CanonicalProfileUrl)]
    [InlineData(ScimCompatibilityProfile.Default, "PATCH", "work", CanonicalProfileUrl)]
    [InlineData(ScimCompatibilityProfile.Okta, "POST", "work", CanonicalProfileUrl)]
    [InlineData(ScimCompatibilityProfile.Entra, "POST", "WORK", SentProfileUrl)]
    [InlineData(ScimCompatibilityProfile.Entra, "PATCH", "WORK", SentProfileUrl)]
    public async Task WriteUserTypeAndProfileUrl_CompatibilityProfile_CanonicalizesExceptOnAnEntraConnection(
        ScimCompatibilityProfile profile,
        string method,
        string expectedType,
        string expectedUrl
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await UseProfileAsync(profile, cancellationToken);
        const string root = "/lifecycle/";
        var id = method == "PATCH"
            ? await CreateWithoutEmailAsync(root, "canonical-" + method, cancellationToken)
            : null;

        // Act
        using var response = id is null
            ? await SendAsync(
                HttpMethod.Post,
                root + "Users",
                "source-a",
                $$"""
                {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"canonical-{{method}}",
                 "profileUrl":"{{SentProfileUrl}}","emails":[{"value":"ada@example.com","type":"WORK"}]}
                """,
                cancellationToken)
            : await SendAsync(
                HttpMethod.Patch,
                root + "Users/" + id,
                "source-a",
                $$"""
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[
                 {"op":"replace","path":"profileUrl","value":"{{SentProfileUrl}}"},
                 {"op":"add","path":"emails","value":[{"value":"ada@example.com","type":"WORK"}]}]}
                """,
                cancellationToken);

        // Assert
        using var user = await ReadAsync(response, cancellationToken);
        Assert.True(response.IsSuccessStatusCode);
        Assert.Equal(
            expectedType,
            user
                .RootElement
                .GetProperty("emails")[0]
                .GetProperty("type")
                .GetString());

        Assert.Equal(
            expectedUrl,
            user
                .RootElement
                .GetProperty("profileUrl")
                .GetString());
    }

    [Theory]
    [InlineData(ScimCompatibilityProfile.Default, "tel:+12015550123")]
    [InlineData(ScimCompatibilityProfile.Okta, "tel:+12015550123")]
    [InlineData(ScimCompatibilityProfile.Entra, "+1 (201) 555-0123")]
    public async Task PostUser_GlobalPhoneNumber_StoresTheTelUriExceptOnAnEntraConnection(
        ScimCompatibilityProfile profile,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await UseProfileAsync(profile, cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "/lifecycle/Users",
            "source-a",
            """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"phone",
             "phoneNumbers":[{"value":"+1 (201) 555-0123","type":"work"}]}
            """,
            cancellationToken);

        // Assert
        using var user = await ReadAsync(response, cancellationToken);
        Assert.True(response.IsSuccessStatusCode);
        Assert.Equal(
            expected,
            user
                .RootElement
                .GetProperty("phoneNumbers")[0]
                .GetProperty("value")
                .GetString());
    }
}
