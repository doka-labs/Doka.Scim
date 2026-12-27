using System.Runtime.CompilerServices;
using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed class ScimDeletedResourceTests
{
    private const string SearchSchema = "urn:ietf:params:scim:api:messages:2.0:SearchRequest";
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string GroupSchema = "urn:ietf:params:scim:schemas:core:2.0:Group";

    public static TheoryData<string, string?> Searches => new()
    {
        { "GET /Users", null },
        { "GET /Users?filter=userName%20eq%20%22gone%22", null },
        { "GET ?filter=userName%20eq%20%22gone%22", null },
        { "POST /Users/.search", """{"filter":"userName eq \"gone\""}""" },
        { "POST /.search", """{"filter":"userName eq \"gone\""}""" },
    };

    [Theory]
    [MemberData(nameof(Searches))]
    public async Task Search_AfterDeletion_OmitsTheResourceThatWasFoundBefore(
        string request,
        string? filter
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var gone = Id(await host.CreateUserAsync("gone", cancellationToken));
        await host.CreateUserAsync("kept", cancellationToken);
        var before = await SearchAsync(host, request, filter, cancellationToken);

        // Act
        using var deletion = await host.SendAsync(HttpMethod.Delete, "/Users/" + gone, cancellationToken);
        var after = await SearchAsync(host, request, filter, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, deletion.StatusCode);
        Assert.Contains(gone, Ids(before));
        Assert.DoesNotContain(gone, Ids(after));
        Assert.Equal(
            before
                .GetProperty("totalResults")
                .GetInt32()
            - 1,
            after
                .GetProperty("totalResults")
                .GetInt32());
    }

    [Fact]
    public async Task GetUsers_AfterDeletion_ListsOnlyTheRemainingUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var gone = Id(await host.CreateUserAsync("gone", cancellationToken));
        var kept = Id(await host.CreateUserAsync("kept", cancellationToken));

        // Act
        using var deletion = await host.SendAsync(HttpMethod.Delete, "/Users/" + gone, cancellationToken);
        var after = await SearchAsync(host, "GET /Users", null, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, deletion.StatusCode);
        Assert.Equal([kept], Ids(after));
    }

    [Fact]
    public async Task Delete_ConflictOfTheHostWithTheRemoval_Returns409AndKeepsTheUser()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var refusal = new StrongBox<bool>();
        var policy = new ScimProviderTestPolicy
        {
            Mapped = () =>
            {
                if (refusal.Value)
                {
                    throw new ScimProtocolException(409, null, "The account is still in use.");
                }
            },
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var user = Id(await host.CreateUserAsync("used", cancellationToken));
        refusal.Value = true;

        // Act
        using var deletion = await host.SendAsync(HttpMethod.Delete, "/Users/" + user, cancellationToken);
        using var read = await host.SendAsync(HttpMethod.Get, "/Users/" + user, cancellationToken);

        // Assert
        Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.OK), (deletion.StatusCode, read.StatusCode));
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("PUT")]
    [InlineData("PATCH")]
    [InlineData("DELETE")]
    public async Task Operation_OnADeletedResource_Returns404(
        string method
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var gone = Id(await host.CreateUserAsync("gone", cancellationToken));
        using var deletion = await host.SendAsync(HttpMethod.Delete, "/Users/" + gone, cancellationToken);
        var body = method switch
        {
            "PUT" => $$"""{"schemas":["{{UserSchema}}"],"userName":"gone"}""",
            "PATCH" => """{"schemas":["urn:ietf:params:scim:api:messages:2.0:PatchOp"],"Operations":["""
                + """{"op":"replace","path":"displayName","value":"x"}]}""",
            _ => null,
        };

        // Act
        using var response = await host.SendAsync(new HttpMethod(method), "/Users/" + gone, cancellationToken, body);
        var text = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NoContent, deletion.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        using var error = JsonDocument.Parse(text);
        Assert.Equal(
            ScimProviderTestHost.ErrorSchema,
            error
                .RootElement
                .GetProperty("schemas")[0]
                .GetString());

        Assert.Equal(
            "404",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            "Resource not found.",
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
    }

    [Fact]
    public async Task Operation_OnTheSameResourceBeforeDeletion_Succeeds()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var kept = Id(await host.CreateUserAsync("kept", cancellationToken));

        // Act
        using var read = await host.SendAsync(HttpMethod.Get, "/Users/" + kept, cancellationToken);
        using var deletion = await host.SendAsync(HttpMethod.Delete, "/Users/" + kept, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, deletion.StatusCode);
    }

    [Fact]
    public async Task Create_WithTheUserNameOfADeletedResource_IsNoConflictAndGetsANewId()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var gone = Id(await host.CreateUserAsync("gone", cancellationToken));
        using var conflict = await host.SendAsync(
            HttpMethod.Post,
            "/Users",
            cancellationToken,
            $$"""{"schemas":["{{UserSchema}}"],"userName":"gone"}""");

        using var deletion = await host.SendAsync(HttpMethod.Delete, "/Users/" + gone, cancellationToken);

        // Act
        var created = await host.CreateUserAsync("gone", cancellationToken);
        var (foundStatus, found) = await host.AnswerAsync(
            HttpMethod.Get,
            "/Users?filter=userName%20eq%20%22gone%22",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, foundStatus);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, deletion.StatusCode);
        Assert.NotEqual(gone, Id(created));
        Assert.Equal([Id(created)], Ids(found));
    }

    [Fact]
    public async Task GroupRead_AfterMemberDeletion_NoLongerListsTheDeletedMember()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var gone = Id(await host.CreateUserAsync("gone", cancellationToken));
        var kept = Id(await host.CreateUserAsync("kept", cancellationToken));
        var group = await host.ReadAsync(
            HttpMethod.Post,
            "/Groups",
            HttpStatusCode.Created,
            cancellationToken,
            $$"""{"schemas":["{{GroupSchema}}"],"displayName":"team","members":[{"value":"{{gone}}"},"""
            + $$"""{"value":"{{kept}}"}]}""");

        // Act
        using var deletion = await host.SendAsync(HttpMethod.Delete, "/Users/" + gone, cancellationToken);
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, "/Groups/" + Id(group), cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(HttpStatusCode.NoContent, deletion.StatusCode);
        Assert.Equal(
            new[] { gone, kept }.Order(StringComparer.Ordinal),
            Members(group)
                .Order(StringComparer.Ordinal));

        Assert.Equal([kept], Members(after));
    }

    private static async Task<JsonElement> SearchAsync(
        ScimProviderTestHost host,
        string request,
        string? filter,
        CancellationToken cancellationToken
    )
    {
        var separator = request.IndexOf(' ', StringComparison.Ordinal);
        var method = new HttpMethod(request[..separator]);
        var body = method == HttpMethod.Post
            ? $$"""{"schemas":["{{SearchSchema}}"],{{Assert.IsType<string>(filter, exactMatch: false)[1..]}}"""
            : null;

        return await host.ReadAsync(method, request[(separator + 1)..], HttpStatusCode.OK, cancellationToken, body);
    }

    private static string Id(
        JsonElement resource
    ) => Assert.IsType<string>(
        resource
            .GetProperty("id")
            .GetString(),
        exactMatch: false);

    private static string[] Ids(
        JsonElement page
    ) => page.TryGetProperty("Resources", out var resources)
        ? resources
            .EnumerateArray()
            .Select(Id)

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray()
        : [];

    private static string[] Members(
        JsonElement group
    ) => group.TryGetProperty("members", out var members)
        ? members
            .EnumerateArray()
            .Select(member => Assert.IsType<string>(
                member
                    .GetProperty("value")
                    .GetString(),
                exactMatch: false))

            // WHY: The fluent chain stays an explicit materialization instead of a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray()
        : [];
}
