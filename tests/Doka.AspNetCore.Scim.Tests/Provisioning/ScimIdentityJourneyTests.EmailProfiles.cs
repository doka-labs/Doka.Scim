namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string SubmittedEmail = "BJensen@Mail.EXAMPLE.com";
    private const string CanonicalEmail = "BJensen@mail.example.com";

    [Theory]
    [InlineData(ScimCompatibilityProfile.Default, "POST", CanonicalEmail)]
    [InlineData(ScimCompatibilityProfile.Default, "PUT", CanonicalEmail)]
    [InlineData(ScimCompatibilityProfile.Default, "PATCH", CanonicalEmail)]
    [InlineData(ScimCompatibilityProfile.Default, "BULK", CanonicalEmail)]
    [InlineData(ScimCompatibilityProfile.Okta, "POST", CanonicalEmail)]
    [InlineData(ScimCompatibilityProfile.Okta, "PUT", CanonicalEmail)]
    [InlineData(ScimCompatibilityProfile.Okta, "PATCH", CanonicalEmail)]
    [InlineData(ScimCompatibilityProfile.Okta, "BULK", CanonicalEmail)]
    [InlineData(ScimCompatibilityProfile.Entra, "POST", SubmittedEmail)]
    [InlineData(ScimCompatibilityProfile.Entra, "PUT", SubmittedEmail)]
    [InlineData(ScimCompatibilityProfile.Entra, "PATCH", SubmittedEmail)]
    [InlineData(ScimCompatibilityProfile.Entra, "BULK", SubmittedEmail)]
    public async Task WriteUserEmail_CompatibilityProfile_CanonicalizesTheDomainExceptOnAnEntraConnection(
        ScimCompatibilityProfile profile,
        string method,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await UseProfileAsync(profile, cancellationToken);
        const string root = "/lifecycle/";
        var id = method is "POST" or "BULK"
            ? null
            : await CreateWithoutEmailAsync(root, "mail-" + method, cancellationToken);

        // Act
        using var response = await SendEmailWriteAsync(root, method, id, "mail-" + method, cancellationToken);

        // Assert
        var answer = await AssertEmailWriteSucceededAsync(response, method, cancellationToken);
        using var stored = await SendAsync(HttpMethod.Get, root + "Users/" + answer, "source-a", cancellationToken);
        using var user = await ReadAsync(stored, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, stored.StatusCode);
        Assert.Equal(expected, StoredEmail(user.RootElement));
    }

    [Fact]
    public async Task PatchUser_OtherAttributeOnAnEntraConnection_KeepsTheEmailSpelling()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await UseProfileAsync(ScimCompatibilityProfile.Entra, cancellationToken);
        const string root = "/lifecycle/";
        var id = await WriteEmailAsync(root, "POST", null, "kept-spelling", cancellationToken);

        // Act
        using var patched = await SendAsync(
            HttpMethod.Patch,
            root + "Users/" + id,
            "source-a",
            """
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
             "Operations":[{"op":"replace","path":"displayName","value":"Barbara"}]}
            """,
            cancellationToken);

        // Assert
        using var user = await ReadAsync(patched, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, patched.StatusCode);
        Assert.Equal(SubmittedEmail, StoredEmail(user.RootElement));
        Assert.Equal(
            "Barbara",
            user
                .RootElement
                .GetProperty("displayName")
                .GetString());
    }

    private async Task UseProfileAsync(
        ScimCompatibilityProfile profile,
        CancellationToken cancellationToken
    )
    {
        App.Services.GetRequiredService<Access>()
            .ServiceBase = new Uri(Assert.IsType<Uri>(Client.BaseAddress, exactMatch: false), "/lifecycle/");

        await ActivateProfileAsync(profile, cancellationToken);
    }

    private async Task<string> CreateWithoutEmailAsync(
        string root,
        string userName,
        CancellationToken cancellationToken
    )
    {
        using var created = await SendAsync(
            HttpMethod.Post,
            root + "Users",
            "source-a",
            $$"""{"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"{{userName}}"}""",
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var user = await ReadAsync(created, cancellationToken);

        return Assert.IsType<string>(
            user
                .RootElement
                .GetProperty("id")
                .GetString(),
            exactMatch: false);
    }

    private async Task<string> WriteEmailAsync(
        string root,
        string method,
        string? id,
        string userName,
        CancellationToken cancellationToken
    )
    {
        using var response = await SendEmailWriteAsync(root, method, id, userName, cancellationToken);

        return await AssertEmailWriteSucceededAsync(response, method, cancellationToken);
    }

    private Task<HttpResponseMessage> SendEmailWriteAsync(
        string root,
        string method,
        string? id,
        string userName,
        CancellationToken cancellationToken
    )
    {
        const string emails = $$"""[{"value":"{{SubmittedEmail}}","type":"work"}]""";
        var user = $$"""{"schemas":"""
            + $$"""["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"{{userName}}","emails":{{emails}}}""";

        return method switch
        {
            "POST" => SendAsync(HttpMethod.Post, root + "Users", "source-a", user, cancellationToken),
            "PUT" => SendAsync(HttpMethod.Put, root + "Users/" + id, "source-a", user, cancellationToken),
            "PATCH" => SendAsync(
                HttpMethod.Patch,
                root + "Users/" + id,
                "source-a",
                $$"""
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
                 "Operations":[{"op":"add","path":"emails","value":{{emails}}}]}
                """,
                cancellationToken),
            _ => SendAsync(
                HttpMethod.Post,
                root + "Bulk",
                "source-a",
                $$"""
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],
                 "Operations":[{"method":"POST","path":"/Users","bulkId":"mail","data":{{user}} }]}
                """,
                cancellationToken),
        };
    }

    /// <summary>Asserts the write succeeded and returns the id of the written user.</summary>
    private static async Task<string> AssertEmailWriteSucceededAsync(
        HttpResponseMessage response,
        string method,
        CancellationToken cancellationToken
    )
    {
        using var result = await ReadAsync(response, cancellationToken);
        Assert.True(response.IsSuccessStatusCode, result.RootElement.GetRawText());
        if (method != "BULK")
        {
            return Assert.IsType<string>(
                result
                    .RootElement
                    .GetProperty("id")
                    .GetString(),
                exactMatch: false);
        }

        var operation = Assert.Single(
            result
                .RootElement
                .GetProperty("Operations")
                .EnumerateArray());

        Assert.Equal(
            "201",
            operation
                .GetProperty("status")
                .GetString());

        var location = Assert.IsType<string>(
            operation
                .GetProperty("location")
                .GetString(),
            exactMatch: false);

        return location[(location.LastIndexOf('/') + 1)..];
    }

    private static string? StoredEmail(
        JsonElement user
    ) => Assert
        .Single(
            user
                .GetProperty("emails")
                .EnumerateArray())
        .GetProperty("value")
        .GetString();
}
