using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed class ScimInvalidUserNameTests
{
    [Theory]
    [MemberData(nameof(Writes))]
    public async Task Write_UserNameOutsideTheProfile_Returns400InvalidValueWithoutEffect(
        string method,
        string escapedName
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var created = await host.CreateUserAsync("existing", cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);
        var user = $$"""{"schemas":["{{ScimTestExchange.UserSchema}}"],"userName":"{{escapedName}}"}""";
        var (send, path, body) = method switch
        {
            "POST" => (HttpMethod.Post, "/Users", user),
            "PUT" => (HttpMethod.Put, "/Users/" + created.Id(), user),
            "PATCH" => (HttpMethod.Patch, "/Users/" + created.Id(),
                $$"""{"schemas":["{{ScimTestExchange.PatchSchema}}"],"Operations":["""
                + $$"""{"op":"replace","path":"userName","value":"{{escapedName}}"}]}"""),
            _ => (HttpMethod.Post, "/Bulk",
                $$"""{"schemas":["{{ScimTestExchange.BulkSchema}}"],"Operations":["""
                + $$"""{"method":"POST","path":"/Users","bulkId":"a","data":{{user}}}]}"""),
        };

        // Act
        var (status, answer) = await host.AnswerAsync(send, path, cancellationToken, body);

        // Assert
        var error = answer;
        if (method == "BULK")
        {
            Assert.Equal(HttpStatusCode.OK, status);
            error = answer
                .GetProperty("Operations")[0]
                .GetProperty("response");
        }
        else
        {
            Assert.Equal(HttpStatusCode.BadRequest, status);
        }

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

        Assert.Equal(1, await host.CountAsync<ScimUser>(cancellationToken));
        Assert.Equal(journal, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    // WHY: A leading space, a symbol and an unassigned code point fail three different rules of the profile.
    public static MatrixTheoryData<string, string> Writes() => new(
        ["POST", "PUT", "PATCH", "BULK"],
        [" existing", "user\\u2603", "user\\u0378"]);
}
