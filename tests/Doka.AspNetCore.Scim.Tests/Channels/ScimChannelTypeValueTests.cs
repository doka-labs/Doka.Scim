using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Channels;

/// <summary>
///     Over HTTP, a channel granted work emails for reading and writing and home emails for reading sees, writes and
///     finds no email of another type.
/// </summary>
public sealed class ScimChannelTypeValueTests
{
    private const string Emails = """
        ,"emails":[{"type":"other","value":"a@other.example"},{"type":"work","value":"a@work.example"},
        {"type":"home","value":"a@home.example"}]
        """;

    [Fact]
    public async Task Get_ChannelGrantedTypeValues_ReturnsOnlyTheElementsOfThoseTypes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = ScimChannelHttp.Policy(ScimTestChannels.All, WorkAndHome);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, policy, cancellationToken);

        // Act
        var user = await host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.Equal(["home=a@home.example", "work=a@work.example"], Values(user));
    }

    [Fact]
    public async Task Put_OfTheVisibleElements_KeepsTheElementsOfOtherTypes()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = ScimChannelHttp.Policy(ScimTestChannels.All, WorkAndHome);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, policy, cancellationToken);

        // Act
        var (status, _) = await host.AnswerAsync(
            HttpMethod.Put,
            "/Users/" + id,
            cancellationToken,
            Put("b@work.example", "a@home.example"));

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            ["home=a@home.example", "other=a@other.example", "work=b@work.example"],
            await StoredAsync(host, policy, id, cancellationToken));
    }

    [Fact]
    public async Task Put_ChangingAReadOnlyTypeValue_Returns403AndKeepsTheElement()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = ScimChannelHttp.Policy(ScimTestChannels.All, WorkAndHome);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, policy, cancellationToken);

        // Act
        var (status, _) = await host.AnswerAsync(
            HttpMethod.Put,
            "/Users/" + id,
            cancellationToken,
            Put("b@work.example", "b@home.example"));

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal(
            ["home=a@home.example", "other=a@other.example", "work=a@work.example"],
            await StoredAsync(host, policy, id, cancellationToken));
    }

    [Fact]
    public async Task Search_FilterOnAHiddenElement_FindsNothing()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = ScimChannelHttp.Policy(ScimTestChannels.All, WorkAndHome);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        await CreateAsync(host, policy, cancellationToken);

        // Act
        var (status, page) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Users/.search",
            cancellationToken,
            Search("a@other.example"));

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            0,
            page
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Fact]
    public async Task Search_FilterOnAVisibleElement_FindsTheUserWithOnlyItsVisibleElements()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = ScimChannelHttp.Policy(ScimTestChannels.All, WorkAndHome);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        await CreateAsync(host, policy, cancellationToken);

        // Act
        var page = await host.ReadAsync(
            HttpMethod.Post,
            "/Users/.search",
            HttpStatusCode.OK,
            cancellationToken,
            Search("a@work.example"));

        // Assert
        var user = Assert.Single(
            page
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(["home=a@home.example", "work=a@work.example"], Values(user));
    }

    [Fact]
    public async Task Bulk_ResponseOfAPatch_CarriesOnlyTheVisibleElements()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = ScimChannelHttp.Policy(ScimTestChannels.All, WorkAndHome);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, policy, cancellationToken);

        // Act
        var envelope = await host.ReadAsync(
            HttpMethod.Post,
            "/Bulk",
            HttpStatusCode.OK,
            cancellationToken,
            ScimChannelHttp.Bulk(
                $$"""
                {"method":"PATCH","path":"/Users/{{id}}","data":{{ScimChannelHttp.Patch(
                    "emails[type eq \\\"work\\\"].value",
                    "b@work.example")}}}
                """));

        // Assert
        var operation = envelope
            .GetProperty("Operations")[0];

        Assert.Equal(
            "200",
            operation
                .GetProperty("status")
                .GetString());

        Assert.Equal(["home=a@home.example", "work=b@work.example"], Values(operation.GetProperty("response")));
    }

    [Fact]
    public async Task Bulk_PatchChangingAReadOnlyTypeValue_Returns403ForThatOperation()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = ScimChannelHttp.Policy(ScimTestChannels.All, WorkAndHome);
        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var id = await CreateAsync(host, policy, cancellationToken);

        // Act
        var envelope = await host.ReadAsync(
            HttpMethod.Post,
            "/Bulk",
            HttpStatusCode.OK,
            cancellationToken,
            ScimChannelHttp.Bulk(
                $$"""
                {"method":"PATCH","path":"/Users/{{id}}","data":{{ScimChannelHttp.Patch(
                    "emails[type eq \\\"home\\\"].value",
                    "b@home.example")}}}
                """));

        // Assert
        Assert.Equal(
            "403",
            envelope
                .GetProperty("Operations")[0]
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            ["home=a@home.example", "other=a@other.example", "work=a@work.example"],
            await StoredAsync(host, policy, id, cancellationToken));
    }

    /// <summary>Grants every user field but emails, work emails to read and write, and home emails to read.</summary>
    private static ScimChannelResourceGrant WorkAndHome(
        ScimResourceTypeDefinition type
    )
    {
        var grant = ScimTestChannels.Except(type, path => path == "emails", path => path == "emails");
        if (type.Name != "User")
        {
            return grant;
        }

        var writes = grant
            .Write
            .Append("emails[type eq \"work\"]")
            .ToList();

        return new ScimChannelResourceGrant(
            type.Name,
            grant
                .Read
                .Append("emails[type eq \"work\"]")
                .Append("emails[type eq \"home\"]")
                .ToList(),
            writes,
            writes.ToDictionary(path => path, _ => 0, StringComparer.Ordinal));
    }

    private static async Task<string> CreateAsync(
        ScimProviderTestHost host,
        ScimProviderTestPolicy policy,
        CancellationToken cancellationToken
    )
    {
        var created = await host.CreateUserAsync("alice", cancellationToken, Emails);
        policy.ChannelOf = _ => ScimChannelHttp.Restricted;

        return created
                .GetProperty("id")
                .GetString()
            ?? throw new InvalidOperationException("The arranged user has no id.");
    }

    /// <summary>Reads the stored emails through the full channel and switches back to the restricted one.</summary>
    private static async Task<string[]> StoredAsync(
        ScimProviderTestHost host,
        ScimProviderTestPolicy policy,
        string id,
        CancellationToken cancellationToken
    )
    {
        policy.ChannelOf = null;
        var stored = await host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);
        policy.ChannelOf = _ => ScimChannelHttp.Restricted;

        return Values(stored);
    }

    private static string[] Values(
        JsonElement user
    ) => user.TryGetProperty("emails", out var emails)
        ? emails
            .EnumerateArray()
            .Select(email => email
                    .GetProperty("type")
                    .GetString()
                + "="
                + email
                    .GetProperty("value")
                    .GetString())
            .Order(StringComparer.Ordinal)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray()
        : [];

    private static string Search(
        string email
    ) => $$"""
        {"schemas":["urn:ietf:params:scim:api:messages:2.0:SearchRequest"],
        "filter":"emails.value eq \"{{email}}\""}
        """;

    private static string Put(
        string work,
        string home
    ) => $$"""
        {"schemas":["urn:ietf:params:scim:schemas:core:2.0:User"],"userName":"alice","emails":[
        {"type":"work","value":"{{work}}"},{"type":"home","value":"{{home}}"}]}
        """;
}
