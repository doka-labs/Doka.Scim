using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimUserAttributeHttpTests
{
    private const string WorkAndHomeEmails = """
        ,"emails":[{"value":"w1@example.com","type":"work","primary":true},
        {"value":"w2@example.com","type":"work"},{"value":"h@example.com","type":"home"}]
        """;

    [Fact]
    public async Task PatchReplace_SelectionMatchingTwoRecords_ReplacesBothAndKeepsOneEqualPair()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = Id(await host.CreateUserAsync("replaced", cancellationToken, WorkAndHomeEmails));

        // Act
        var (status, answer) = await PatchEmailsAsync(
            host,
            id,
            """emails[type eq \"work\"]""",
            """{"value":"new@example.com","type":"work"}""",
            cancellationToken);

        var (_, stored) = await host.AnswerAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(["work:new@example.com", "home:h@example.com"], EmailPairs(answer));
        Assert.Equal(["work:new@example.com", "home:h@example.com"], EmailPairs(stored));
    }

    [Fact]
    public async Task PatchReplace_RecordReplacedWithThePairOfAnUnselectedRecord_KeepsOneRecordWithBothChildren()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var id = Id(
            await host.CreateUserAsync(
                "collided",
                cancellationToken,
                """
                ,"emails":[{"value":"h@example.com","type":"home","display":"Home","primary":false},
                {"value":"w1@example.com","type":"work","primary":true}]
                """));

        // Act
        var (status, answer) = await PatchEmailsAsync(
            host,
            id,
            """emails[value eq \"w1@example.com\"]""",
            """{"value":"h@example.com","type":"home","primary":true}""",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        var email = Assert.Single(
            answer
                .GetProperty("emails")
                .EnumerateArray());

        Assert.Equal(
            "Home",
            email
                .GetProperty("display")
                .GetString());

        Assert.True(
            email
                .GetProperty("primary")
                .GetBoolean());
    }

    [Theory]
    [InlineData("POST")]
    [InlineData("PUT")]
    public async Task Write_ListWithTheSamePairTwice_Returns400InvalidValue(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        const string body = """
            {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"twice",
            "emails":[{"value":"a@example.com","type":"work"},{"value":"a@example.com","type":"work"}]}
            """;

        var path = method == "POST"
            ? "/Users"
            : "/Users/" + Id(await host.CreateUserAsync("twice", cancellationToken));

        // Act
        var (status, answer) = await host.AnswerAsync(
            method == "POST"
                ? HttpMethod.Post
                : HttpMethod.Put,
            path,
            cancellationToken,
            body);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(
            "invalidValue",
            answer
                .GetProperty("scimType")
                .GetString());
    }

    private static Task<(HttpStatusCode Status, JsonElement Body)> PatchEmailsAsync(
        ScimProviderTestHost host,
        string id,
        string path,
        string value,
        CancellationToken cancellationToken
    ) => host.AnswerAsync(
        HttpMethod.Patch,
        "/Users/" + id,
        cancellationToken,
        $$"""
        {"schemas":["{{PatchSchema}}"],"Operations":[{"op":"replace","path":"{{path}}","value":{{value}}}]}
        """);

    private static string[] EmailPairs(
        JsonElement user
    ) => user
        .GetProperty("emails")
        .EnumerateArray()
        .Select(email => email
                .GetProperty("type")
                .GetString()
            + ":"
            + email
                .GetProperty("value")
                .GetString())

        // WHY: The fluent chain stays an explicit materialization instead of a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();
}
