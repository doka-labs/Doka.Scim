using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed class ScimPutOmissionTests
{
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string GroupSchema = "urn:ietf:params:scim:schemas:core:2.0:Group";

    private static readonly string[] s_optionalUserMembers =
    [
        "externalId", "displayName", "nickName", "title", "active", "name", ScimProviderTestHost.EnterpriseSchema,
    ];

    [Theory]
    [InlineData("")]
    [InlineData("?attributes=userName")]
    [InlineData("?excludedAttributes=name")]
    public async Task PutUser_BodyOmitsOptionalMembers_RemovesThemWhateverTheResponseProjection(
        string projection
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var (user, _) = await ArrangeAsync(host, cancellationToken);
        var before = await host.ReadAsync(HttpMethod.Get, "/Users/" + user, HttpStatusCode.OK, cancellationToken);

        // Act
        var (putStatus, _) = await host.AnswerAsync(
            HttpMethod.Put,
            "/Users/" + user + projection,
            cancellationToken,
            $$"""{"schemas":["{{UserSchema}}"],"userName":"full","emails":[{"value":"a@example.com"}]}""");

        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + user, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, putStatus);
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.All(s_optionalUserMembers, member => Assert.True(before.TryGetProperty(member, out _), member));
        Assert.All(s_optionalUserMembers, member => Assert.False(after.TryGetProperty(member, out _), member));
        Assert.Equal(
            "full",
            after
                .GetProperty("userName")
                .GetString());

        Assert.Equal(
            ["value"],
            Assert
                .Single(
                    after
                        .GetProperty("emails")
                        .EnumerateArray())
                .EnumerateObject()
                .Select(member => member.Name));

        Assert.Equal(
            [UserSchema],
            after
                .GetProperty("schemas")
                .EnumerateArray()
                .Select(schema => schema.GetString()));
    }

    [Fact]
    public async Task PutUser_BodyOmitsTheReadOnlyGroups_KeepsTheMembership()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var (user, group) = await ArrangeAsync(host, cancellationToken);

        // Act
        var (putStatus, _) = await host.AnswerAsync(
            HttpMethod.Put,
            "/Users/" + user,
            cancellationToken,
            $$"""{"schemas":["{{UserSchema}}"],"userName":"full"}""");

        var (userAfterStatus, userAfter) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + user, cancellationToken);
        var (groupAfterStatus, groupAfter) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Groups/" + group,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, putStatus);
        Assert.Equal(HttpStatusCode.OK, userAfterStatus);
        Assert.Equal(HttpStatusCode.OK, groupAfterStatus);
        Assert.Equal(
            group,
            Assert
                .Single(
                    userAfter
                        .GetProperty("groups")
                        .EnumerateArray())
                .GetProperty("value")
                .GetString());

        Assert.Equal(
            user,
            Assert
                .Single(
                    groupAfter
                        .GetProperty("members")
                        .EnumerateArray())
                .GetProperty("value")
                .GetString());
    }

    [Fact]
    public async Task PutUser_BodyOmitsTheWriteOnlyPassword_KeepsTheStoredPassword()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var (user, _) = await ArrangeAsync(host, cancellationToken);
        var before = await host.CountAsync<ScimUser>(stored => stored.PasswordVerifier != null, cancellationToken);

        // Act
        var (putStatus, _) = await host.AnswerAsync(
            HttpMethod.Put,
            "/Users/" + user,
            cancellationToken,
            $$"""{"schemas":["{{UserSchema}}"],"userName":"full"}""");

        var after = await host.CountAsync<ScimUser>(stored => stored.PasswordVerifier != null, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, putStatus);
        Assert.Equal(1, before);
        Assert.Equal(1, after);
    }

    [Fact]
    public async Task PutUser_BodyWithANewWriteOnlyPassword_ReplacesTheStoredVerifier()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var (user, _) = await ArrangeAsync(host, cancellationToken);

        // Act
        var (putStatus, put) = await host.AnswerAsync(
            HttpMethod.Put,
            "/Users/" + user,
            cancellationToken,
            $$"""{"schemas":["{{UserSchema}}"],"userName":"full","password":"Changed-0987654321"}""");

        var previous = await host.VerifyPasswordsAsync("Secret-1234567890", cancellationToken);
        var replacement = await host.VerifyPasswordsAsync("Changed-0987654321", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, putStatus);
        Assert.False(put.TryGetProperty("password", out _));
        Assert.Equal([false], previous);
        Assert.Equal([true], replacement);
    }

    [Theory]
    [InlineData("""{"schemas":["{0}"],"displayName":"without the name"}""")]
    [InlineData("""{"schemas":["{0}"],"userName":null,"displayName":"null name"}""")]
    [InlineData("""{"schemas":["{0}"],"userName":"","displayName":"empty name"}""")]
    public async Task PutUser_BodyLacksTheRequiredUserName_Returns400InvalidValueWithoutEffect(
        string body
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var (user, _) = await ArrangeAsync(host, cancellationToken);
        var before = await host.ReadAsync(HttpMethod.Get, "/Users/" + user, HttpStatusCode.OK, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Act
        var (errorStatus, error) = await host.AnswerAsync(
            HttpMethod.Put,
            "/Users/" + user,
            cancellationToken,
            body.Replace("{0}", UserSchema, StringComparison.Ordinal));

        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + user, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, errorStatus);
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        AssertSchemaError(error);
        Assert.Equal(before.GetRawText(), after.GetRawText());
        Assert.Equal(journal, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Fact]
    public async Task PutGroup_BodyOmitsMembersAndExternalId_RemovesThem()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var (user, group) = await ArrangeAsync(host, cancellationToken);

        // Act
        var (putStatus, _) = await host.AnswerAsync(
            HttpMethod.Put,
            "/Groups/" + group,
            cancellationToken,
            $$"""{"schemas":["{{GroupSchema}}"],"displayName":"team"}""");

        var (groupAfterStatus, groupAfter) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Groups/" + group,
            cancellationToken);

        var (userAfterStatus, userAfter) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + user, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, putStatus);
        Assert.Equal(HttpStatusCode.OK, groupAfterStatus);
        Assert.Equal(HttpStatusCode.OK, userAfterStatus);
        Assert.False(groupAfter.TryGetProperty("members", out _));
        Assert.False(groupAfter.TryGetProperty("externalId", out _));
        Assert.False(userAfter.TryGetProperty("groups", out _));
        Assert.Equal(
            "team",
            groupAfter
                .GetProperty("displayName")
                .GetString());
    }

    [Fact]
    public async Task PutGroup_BodyLacksTheRequiredDisplayName_Returns400InvalidValueWithoutEffect()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var (_, group) = await ArrangeAsync(host, cancellationToken);
        var before = await host.ReadAsync(HttpMethod.Get, "/Groups/" + group, HttpStatusCode.OK, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Act
        var (errorStatus, error) = await host.AnswerAsync(
            HttpMethod.Put,
            "/Groups/" + group,
            cancellationToken,
            $$"""{"schemas":["{{GroupSchema}}"],"externalId":"without the name"}""");

        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Groups/" + group, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, errorStatus);
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        AssertSchemaError(error);
        Assert.Equal(before.GetRawText(), after.GetRawText());
        Assert.Equal(journal, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    private static async Task<(string User, string Group)> ArrangeAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    )
    {
        var user = await host.ReadAsync(
            HttpMethod.Post,
            "/Users",
            HttpStatusCode.Created,
            cancellationToken,
            $$"""
            {"schemas":["{{UserSchema}}","{{ScimProviderTestHost.EnterpriseSchema}}"],"userName":"full",
            "externalId":"ext","displayName":"Shown","nickName":"Nick","title":"T","active":false,
            "password":"Secret-1234567890","name":{"givenName":"G","familyName":"F"},"emails":[{"value":"a@example.com",
            "type":"work","display":"A","primary":true}],"{{ScimProviderTestHost.EnterpriseSchema}}":{"department":"D",
            "employeeNumber":"7"} }
            """);

        var id = Assert.IsType<string>(
            user
                .GetProperty("id")
                .GetString(),
            exactMatch: false);

        var group = await host.ReadAsync(
            HttpMethod.Post,
            "/Groups",
            HttpStatusCode.Created,
            cancellationToken,
            $$"""{"schemas":["{{GroupSchema}}"],"displayName":"team","externalId":"g-ext","members":["""
            + $$"""{"value":"{{id}}"}]}""");

        return (id, Assert.IsType<string>(
            group
                .GetProperty("id")
                .GetString(),
            exactMatch: false));
    }

    private static void AssertSchemaError(
        JsonElement error
    )
    {
        Assert.Equal(
            ScimProviderTestHost.ErrorSchema,
            Assert
                .Single(
                    error
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(
            "400",
            error
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "invalidValue",
            error
                .GetProperty("scimType")
                .GetString());

        Assert.Equal(
            "The resource does not satisfy its schema.",
            error
                .GetProperty("detail")
                .GetString());
    }
}
