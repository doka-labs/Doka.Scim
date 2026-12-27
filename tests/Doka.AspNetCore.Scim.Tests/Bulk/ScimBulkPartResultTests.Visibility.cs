using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkPartResultTests
{
    [Fact]
    public async Task PostBulk_CreateUserWithAPassword_ReturnsTheResourceWithoutPasswordOrVerifier()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);

        // Act
        var envelope = await BulkAsync(
            host,
            $$$"""
            {"method":"POST","path":"/Users","bulkId":"new","data":{"schemas":["{{{UserSchema}}}"],"userName":"secret",
            "displayName":"Shown","password":"{{{PasswordText}}}"}}
            """,
            cancellationToken);

        var operation = envelope
            .GetProperty("Operations")[0];

        var resource = operation.GetProperty("response");
        var verifiers = await host.CountAsync<ScimUser>(user => user.PasswordVerifier != null, cancellationToken);

        // Assert
        Assert.Equal("201", Text(operation, "status"));
        Assert.Equal(s_userMembers, Members(resource));
        Assert.Equal(s_metaMembers, Members(resource.GetProperty("meta")));
        Assert.DoesNotContain("password", envelope.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(PasswordText, envelope.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(1, verifiers);
    }

    [Theory]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    public async Task PostBulk_PasswordAssignedToAStoredUser_ReturnsTheResourceWithoutPasswordOrVerifier(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = await CreateAsync(host, cancellationToken);
        var operation = method == "PUT"
            ? Replace(id, "subject", $""","displayName":"Shown","password":"{PasswordText}" """)
            : $$$"""
            {"method":"PATCH","path":"/Users/{{{id}}}",
            "data":{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":[{"op":"replace",
            "value":{"displayName":"Shown","password":"{{{PasswordText}}}"}}]}}
            """;

        // Act
        var envelope = await BulkAsync(host, operation, cancellationToken);
        var part = envelope
            .GetProperty("Operations")[0];

        var resource = part.GetProperty("response");
        var verifiers = await host.CountAsync<ScimUser>(user => user.PasswordVerifier != null, cancellationToken);

        // Assert
        Assert.Equal("200", Text(part, "status"));
        Assert.Equal(s_userMembers, Members(resource));
        Assert.Equal(s_metaMembers, Members(resource.GetProperty("meta")));
        Assert.DoesNotContain("password", envelope.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(PasswordText, envelope.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(1, verifiers);
    }

    [Fact]
    public async Task PostBulk_CreateByACallerWithoutReadAccess_ReturnsOnlyTheIdentityOfTheStoredUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { CanReadField = (_, name) => name is "id" or "schemas" };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        var envelope = await BulkAsync(
            host,
            $$$"""
            {"method":"POST","path":"/Users","bulkId":"new","data":{"schemas":["{{{UserSchema}}}"],"userName":"unseen",
            "displayName":"Concealed"}}
            """,
            cancellationToken);

        var operation = envelope
            .GetProperty("Operations")[0];

        var resource = operation.GetProperty("response");
        var id = Assert.IsType<string>(Text(resource, "id"), exactMatch: false);
        policy.CanReadField = (_, _) => true;
        var (storedStatus, stored) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, storedStatus);
        Assert.Equal("201", Text(operation, "status"));
        Assert.Equal([.. s_createdMembers, "response"], Members(operation));
        Assert.Equal(s_minimalMembers, Members(resource));
        Assert.Equal(
            UserSchema,
            Assert
                .Single(
                    resource
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(ScimProviderTestPolicy.ServiceBase + "/Users/" + id, Text(operation, "location"));
        Assert.DoesNotContain("unseen", envelope.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("Concealed", envelope.GetRawText(), StringComparison.Ordinal);
        Assert.Equal("unseen", Text(stored, "userName"));
        Assert.Equal("Concealed", Text(stored, "displayName"));
    }

    [Theory]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    public async Task PostBulk_ChangeByACallerWithoutReadAccess_ReturnsOnlyTheIdentityOfTheChangedUser(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy();
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, cancellationToken);
        policy.CanReadField = (_, name) => name is "id" or "schemas";
        var operation = method == "PUT"
            ? Replace(id, "subject", ""","displayName":"Concealed" """)
            : Patch(id, "displayName", "Concealed", null);

        // Act
        var envelope = await BulkAsync(host, operation, cancellationToken);
        var part = envelope
            .GetProperty("Operations")[0];

        var resource = part.GetProperty("response");
        policy.CanReadField = (_, _) => true;
        var (storedStatus, stored) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, storedStatus);
        Assert.Equal("200", Text(part, "status"));
        Assert.Equal([.. s_updatedMembers, "response"], Members(part));
        Assert.Equal(s_minimalMembers, Members(resource));
        Assert.Equal(id, Text(resource, "id"));
        Assert.DoesNotContain("subject", envelope.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("Concealed", envelope.GetRawText(), StringComparison.Ordinal);
        Assert.Equal("Concealed", Text(stored, "displayName"));
    }

    [Fact]
    public async Task PostBulk_CreateByACallerWhoMayNotReadTheIdentity_Returns404AndStoresNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy { CanReadField = (_, name) => name is "schemas" };
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);

        // Act
        var envelope = await BulkAsync(host, Create, cancellationToken);
        var operation = envelope
            .GetProperty("Operations")[0];

        var error = operation.GetProperty("response");

        // Assert
        Assert.Equal("404", Text(operation, "status"));
        Assert.Equal(s_errorMembers, Members(error));
        Assert.Equal("404", Text(error, "status"));
        Assert.Equal("Resource not found.", Text(error, "detail"));
        Assert.DoesNotContain("created", envelope.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(0, await host.CountAsync<ScimUser>(cancellationToken));
        Assert.Equal(0, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }
}
