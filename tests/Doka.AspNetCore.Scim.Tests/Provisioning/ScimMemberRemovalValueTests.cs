using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed class ScimMemberRemovalValueTests
{
    public static TheoryData<string, string> RemovalsCarryingAValue() => new()
    {
        { "members", """[{"value":"{first}"}]""" },
        { "members", """[{"value":"{first}"},{"value":"{second}"}]""" },
        { "members", """[{"value":"unknown"}]""" },
        { "members", "null" },
        { "members", "[]" },
        { "members", "{}" },
        { "members", "\"{first}\"" },
        { "members", "5" },
        { "MEMBERS", """[{"value":"{first}"}]""" },
        { ScimTestExchange.GroupSchema + ":members", """[{"value":"{first}"}]""" },
    };

    // WHY: RFC 7644 section 3.5.2.2 removes every value of an unfiltered multi-valued path, and RFC 6902 section 4
    // requires the value that remove does not define to be ignored; only the Entra profile reads it (D-027).
    [Theory]
    [MemberData(nameof(RemovalsCarryingAValue))]
    public async Task PatchGroup_RemoveOfTheWholeMemberListCarryingAValue_RemovesEveryMember(
        string path,
        string value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var team = await CreateTeamAsync(host, cancellationToken);

        // Act
        var (patchStatus, _) = await host.AnswerAsync(
            HttpMethod.Patch,
            team.Path,
            cancellationToken,
            Patch(Removal(path, team.Fill(value))));

        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, team.Path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, patchStatus);
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.False(after.TryGetProperty("members", out _));
        Assert.NotEqual(team.Version, after.Version());
    }

    [Fact]
    public async Task PatchGroup_OperationBesideTheRemovalCarryingAValue_AppliesBoth()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var team = await CreateTeamAsync(host, cancellationToken);
        const string rename = """{"op":"replace","path":"displayName","value":"renamed"}""";
        var removal = Removal("members", team.Fill("""[{"value":"{first}"}]"""));

        // Act
        var (patchStatus, _) = await host.AnswerAsync(
            HttpMethod.Patch,
            team.Path,
            cancellationToken,
            Patch(rename + "," + removal));

        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, team.Path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, patchStatus);
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(
            "renamed",
            after
                .GetProperty("displayName")
                .GetString());

        Assert.False(after.TryGetProperty("members", out _));
    }

    [Theory]
    [MemberData(nameof(RemovalsCarryingAValue))]
    public async Task PostBulk_PatchRemovingTheWholeMemberListWithAValue_RemovesEveryMember(
        string path,
        string value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var team = await CreateTeamAsync(host, cancellationToken);
        var operation =
            $$"""{"method":"PATCH","path":"{{team.Path}}","data":{{Patch(Removal(path, team.Fill(value)))}}}""";

        // Act
        var (answerStatus, answer) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Bulk",
            cancellationToken,
            Bulk(operation));

        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, team.Path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answerStatus);
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(
            "200",
            Assert
                .Single(
                    answer
                        .GetProperty("Operations")
                        .EnumerateArray())
                .GetProperty("status")
                .GetString());

        Assert.False(after.TryGetProperty("members", out _));
    }

    [Fact]
    public async Task PostBulk_MemberRemovalCarryingAValueBesideAnotherOperation_AppliesBoth()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var team = await CreateTeamAsync(host, cancellationToken);
        var removal = Patch(Removal("members", team.Fill("""[{"value":"{first}"}]""")));
        var operations = $$$"""
            {"method":"PATCH","path":"{{{team.Path}}}","data":{{{removal}}}},
            {"method":"POST","path":"/Users","bulkId":"new","data":{"schemas":["{{{ScimTestExchange.UserSchema}}}"],
            "userName":"third"}}
            """;

        // Act
        var (answerStatus, answer) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Bulk",
            cancellationToken,
            Bulk(operations));

        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, team.Path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, answerStatus);
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(
            ["200", "201"],
            answer
                .GetProperty("Operations")
                .EnumerateArray()
                .Select(result => result
                    .GetProperty("status")
                    .GetString())
                .ToArray());

        Assert.False(after.TryGetProperty("members", out _));
        Assert.Equal(3, await host.CountAsync<ScimUser>(cancellationToken));
    }

    [Fact]
    public async Task PatchGroup_RemoveOfTheWholeMemberListWithoutAValue_RemovesEveryMember()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var team = await CreateTeamAsync(host, cancellationToken);

        // Act
        var (patchStatus, _) = await host.AnswerAsync(
            HttpMethod.Patch,
            team.Path,
            cancellationToken,
            Patch("""{"op":"remove","path":"members"}"""));

        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, team.Path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, patchStatus);
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.False(after.TryGetProperty("members", out _));
        Assert.NotEqual(team.Version, after.Version());
    }

    [Fact]
    public async Task PatchGroup_RemoveThroughAValueFilter_RemovesOnlyThatMember()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var team = await CreateTeamAsync(host, cancellationToken);
        var removal = team.Fill("""{"op":"remove","path":"members[value eq \"{first}\"]"}""");

        // Act
        var (patchStatus, _) = await host.AnswerAsync(HttpMethod.Patch, team.Path, cancellationToken, Patch(removal));
        var (afterStatus, after) = await host.AnswerAsync(HttpMethod.Get, team.Path, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, patchStatus);
        Assert.Equal(HttpStatusCode.OK, afterStatus);
        Assert.Equal(
            team.Second,
            Assert
                .Single(
                    after
                        .GetProperty("members")
                        .EnumerateArray())
                .GetProperty("value")
                .GetString());
    }

    private static string Removal(
        string path,
        string value
    ) => $$"""{"op":"remove","path":"{{path}}","value":{{value}}}""";

    private static string Patch(
        string operations
    ) => $$"""{"schemas":["{{ScimTestExchange.PatchSchema}}"],"Operations":[{{operations}}]}""";

    private static string Bulk(
        string operations
    ) => $$"""{"schemas":["{{ScimTestExchange.BulkSchema}}"],"Operations":[{{operations}}]}""";

    private static async Task<Team> CreateTeamAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    )
    {
        var first = (await host.CreateUserAsync("first", cancellationToken)).Id();
        var second = (await host.CreateUserAsync("second", cancellationToken)).Id();
        var group = await host.ReadAsync(
            HttpMethod.Post,
            "/Groups",
            HttpStatusCode.Created,
            cancellationToken,
            $$"""
            {"schemas":["{{ScimTestExchange.GroupSchema}}"],"displayName":"team","members":[{"value":"{{first}}"},
            {"value":"{{second}}"}]}
            """);

        return new Team("/Groups/" + group.Id(), group.Version(), first, second);
    }

    private sealed record Team(
        string Path,
        string Version,
        string First,
        string Second
    )
    {
        internal string Fill(
            string template
        ) => template
            .Replace("{first}", First, StringComparison.Ordinal)
            .Replace("{second}", Second, StringComparison.Ordinal);
    }
}
