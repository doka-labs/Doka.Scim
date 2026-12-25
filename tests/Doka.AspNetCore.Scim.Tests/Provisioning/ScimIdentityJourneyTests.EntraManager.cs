namespace Doka.AspNetCore.Scim.Tests.Provisioning;

/// <summary>The manager of a user in the forms of Entra ID, sent alone and as a part of a Bulk request.</summary>
public sealed partial class ScimIdentityJourneyTests
{
    private const string EnterpriseUrn = "urn:ietf:params:scim:schemas:extension:enterprise:2.0:User";

    [Theory]
    [InlineData("PATCH", "manager", """[{"$ref":"BASEUsers/ID","value":"ID"}]""", true)]
    [InlineData("PATCH", "manager", "\"ID\"", false)]
    [InlineData("PATCH", EnterpriseUrn + ":manager", "\"ID\"", false)]
    [InlineData("BULK", "manager", """[{"$ref":"BASEUsers/ID","value":"ID"}]""", true)]
    [InlineData("BULK", "manager", "\"ID\"", false)]
    [InlineData("BULK", EnterpriseUrn + ":manager", "\"ID\"", false)]
    public async Task PatchUser_EntraManagerForm_ReplacesTheManager(
        string method,
        string path,
        string form,
        bool keepsReference
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await UseProfileAsync(ScimCompatibilityProfile.Entra, cancellationToken);
        var root = new Uri(Assert.IsType<Uri>(Client.BaseAddress, exactMatch: false), "/lifecycle/").AbsoluteUri;
        var first = await CreateWithoutEmailAsync("/lifecycle/", "first-boss", cancellationToken);
        var second = await CreateWithoutEmailAsync("/lifecycle/", "second-boss", cancellationToken);
        var user = await CreateWithoutEmailAsync("/lifecycle/", "managed", cancellationToken);
        var assigned = await PatchManagerAsync(
            "PATCH",
            user,
            EnterpriseUrn + ":manager",
            $$"""{"value":"{{first}}","$ref":"{{root}}Users/{{first}}"}""",
            cancellationToken);

        RequireOutcome(HttpStatusCode.OK, assigned.Status);

        // Act
        var changed = await PatchManagerAsync(
            method,
            user,
            path,
            form
                .Replace("BASE", root, StringComparison.Ordinal)
                .Replace("ID", second, StringComparison.Ordinal),
            cancellationToken);

        // Assert
        Assert.True(changed.Status == HttpStatusCode.OK, changed.Text);
        var manager = await ReadManagerAsync(user, cancellationToken);
        Assert.Equal(
            second,
            manager
                .GetProperty("value")
                .GetString());

        Assert.Equal(keepsReference, manager.TryGetProperty("$ref", out _));
    }

    [Theory]
    [InlineData("PATCH", "manager", "\"ID\"", "invalidPath")]
    [InlineData("PATCH", EnterpriseUrn + ":manager", "\"ID\"", "invalidValue")]
    [InlineData("BULK", "manager", "\"ID\"", "invalidPath")]
    [InlineData("BULK", EnterpriseUrn + ":manager", "\"ID\"", "invalidValue")]
    public async Task PatchUser_EntraManagerFormOutsideTheProfile_IsRejected(
        string method,
        string path,
        string form,
        string expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await UseProfileAsync(ScimCompatibilityProfile.Default, cancellationToken);
        var boss = await CreateWithoutEmailAsync("/lifecycle/", "boss", cancellationToken);
        var user = await CreateWithoutEmailAsync("/lifecycle/", "managed", cancellationToken);

        // Act
        var rejected = await PatchManagerAsync(
            method,
            user,
            path,
            form.Replace("ID", boss, StringComparison.Ordinal),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, rejected.Status);
        Assert.Contains(expected, rejected.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("manager", """[{"value":"ID"}]""")]
    [InlineData(EnterpriseUrn + ":manager", """{"value":"ID"}""")]
    public async Task PatchUser_ManagerIdentifierContradictingTheStoredReference_IsRejectedForTheListAndTheObject(
        string path,
        string form
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await UseProfileAsync(ScimCompatibilityProfile.Entra, cancellationToken);
        var root = new Uri(Assert.IsType<Uri>(Client.BaseAddress, exactMatch: false), "/lifecycle/").AbsoluteUri;
        var first = await CreateWithoutEmailAsync("/lifecycle/", "first-boss", cancellationToken);
        var second = await CreateWithoutEmailAsync("/lifecycle/", "second-boss", cancellationToken);
        var user = await CreateWithoutEmailAsync("/lifecycle/", "managed", cancellationToken);
        var assigned = await PatchManagerAsync(
            "PATCH",
            user,
            EnterpriseUrn + ":manager",
            $$"""{"value":"{{first}}","$ref":"{{root}}Users/{{first}}"}""",
            cancellationToken);

        RequireOutcome(HttpStatusCode.OK, assigned.Status);

        // Act
        var rejected = await PatchManagerAsync(
            "PATCH",
            user,
            path,
            form.Replace("ID", second, StringComparison.Ordinal),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, rejected.Status);
        Assert.Contains("invalidValue", rejected.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("""[{"value":"bulkId:boss"}]""")]
    [InlineData("\"bulkId:boss\"")]
    public async Task Bulk_EntraManagerNamingAUserOfTheRequest_StoresItsIdentifier(
        string form
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await UseProfileAsync(ScimCompatibilityProfile.Entra, cancellationToken);
        var user = await CreateWithoutEmailAsync("/lifecycle/", "managed", cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Post,
            "/lifecycle/Bulk",
            "source-a",
            $$"""
            {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],"Operations":[
             {"method":"PATCH","path":"/Users/{{user}}","data":{{ManagerPatch("manager", form)}} },
             {"method":"POST","path":"/Users","bulkId":"boss","data":{
              "schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"new-boss"} }]}
            """,
            cancellationToken);

        // Assert
        var text = await response.Content.ReadAsStringAsync(cancellationToken);
        Assert.True(response.IsSuccessStatusCode, text);
        var stored = (await ReadManagerAsync(user, cancellationToken))
            .GetProperty("value")
            .GetString();

        Assert.NotNull(stored);
        Assert.DoesNotContain("bulkId", stored, StringComparison.Ordinal);
        Assert.Contains("/Users/" + stored, text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PatchUser_EntraManagerIdentifierWithoutAStoredReference_ChangesTheManager()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await UseProfileAsync(ScimCompatibilityProfile.Entra, cancellationToken);
        var first = await CreateWithoutEmailAsync("/lifecycle/", "first-boss", cancellationToken);
        var second = await CreateWithoutEmailAsync("/lifecycle/", "second-boss", cancellationToken);
        var user = await CreateWithoutEmailAsync("/lifecycle/", "managed", cancellationToken);

        var assigned = await PatchManagerAsync(
            "PATCH",
            user,
            EnterpriseUrn + ":manager",
            $$"""{"value":"{{first}}"}""",
            cancellationToken);

        RequireOutcome(HttpStatusCode.OK, assigned.Status);
        var grants = App.Services.GetRequiredService<Access>();
        grants.DeniedWritePath = "manager.$ref";

        // Act
        var changed = await PatchManagerAsync("PATCH", user, "manager", $"\"{second}\"", cancellationToken);

        // Assert
        Assert.True(changed.Status == HttpStatusCode.OK, changed.Text);
        Assert.Equal(
            second,
            (await ReadManagerAsync(user, cancellationToken))
            .GetProperty("value")
            .GetString());
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task PatchUser_EntraManagerIdentifierWithoutTheRightToWriteTheReference_KeepsTheManager(
        bool storesReference,
        bool hidesReference
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await UseProfileAsync(ScimCompatibilityProfile.Entra, cancellationToken);
        var root = new Uri(Assert.IsType<Uri>(Client.BaseAddress, exactMatch: false), "/lifecycle/").AbsoluteUri;
        var first = await CreateWithoutEmailAsync("/lifecycle/", "first-boss", cancellationToken);
        var second = await CreateWithoutEmailAsync("/lifecycle/", "second-boss", cancellationToken);
        var user = await CreateWithoutEmailAsync("/lifecycle/", "managed", cancellationToken);
        var reference = storesReference
            ? ",\"$ref\":\"" + root + "Users/" + first + "\""
            : string.Empty;

        var assigned = await PatchManagerAsync(
            "PATCH",
            user,
            EnterpriseUrn + ":manager",
            $$"""{"value":"{{first}}"{{reference}} }""",
            cancellationToken);

        RequireOutcome(HttpStatusCode.OK, assigned.Status);
        var grants = App.Services.GetRequiredService<Access>();
        grants.DeniedWritePath = "manager.$ref";
        grants.HideManagerReferences = hidesReference;

        // Act
        var changed = await PatchManagerAsync("PATCH", user, "manager", $"\"{second}\"", cancellationToken);

        // Assert
        grants.HideManagerReferences = false;
        Assert.True(changed.Status == HttpStatusCode.Forbidden, changed.Text);
        Assert.Equal(
            first,
            (await ReadManagerAsync(user, cancellationToken))
            .GetProperty("value")
            .GetString());
    }

    private static string ManagerPatch(
        string path,
        string value
    ) => $$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],
         "Operations":[{"op":"Add","path":"{{path}}","value":{{value}} }]}
        """;

    /// <summary>Sends the PATCH and returns its own status, also when it is a part of a Bulk request.</summary>
    private async Task<(HttpStatusCode Status, string Text)> PatchManagerAsync(
        string method,
        string user,
        string path,
        string value,
        CancellationToken cancellationToken
    )
    {
        var patch = ManagerPatch(path, value);
        using var response = method == "PATCH"
            ? await SendAsync(HttpMethod.Patch, "/lifecycle/Users/" + user, "source-a", patch, cancellationToken)
            : await SendAsync(
                HttpMethod.Post,
                "/lifecycle/Bulk",
                "source-a",
                $$"""
                {"schemas":["urn:ietf:params:scim:api:messages:2.0:BulkRequest"],
                 "Operations":[{"method":"PATCH","path":"/Users/{{user}}","data":{{patch}} }]}
                """,
                cancellationToken);

        using var answer = await ReadAsync(response, cancellationToken);
        var text = answer.RootElement.GetRawText();
        if (method == "PATCH")
        {
            return (response.StatusCode, text);
        }

        var part = answer
            .RootElement
            .GetProperty("Operations")[0]
            .GetProperty("status")
            .GetString();

        return ((HttpStatusCode)int.Parse(part ?? "0", CultureInfo.InvariantCulture), text);
    }

    private async Task<JsonElement> ReadManagerAsync(
        string user,
        CancellationToken cancellationToken
    )
    {
        using var stored = await SendAsync(HttpMethod.Get, "/lifecycle/Users/" + user, "source-a", cancellationToken);

        using var body = await ReadAsync(stored, cancellationToken);

        return body
            .RootElement
            .GetProperty(EnterpriseUrn)
            .GetProperty("manager")
            .Clone();
    }
}
