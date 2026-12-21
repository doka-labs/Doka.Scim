using System.Globalization;
using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed class ScimRepeatedMemberTests
{
    private const string Marker = "repeated-marker";
    private const string Repeated = "An object contains repeated member names.";
    private const string UserSchema = "urn:ietf:params:scim:schemas:core:2.0:User";
    private const string GroupSchema = "urn:ietf:params:scim:schemas:core:2.0:Group";
    private const string PatchSchema = "urn:ietf:params:scim:api:messages:2.0:PatchOp";
    private const string SearchSchema = "urn:ietf:params:scim:api:messages:2.0:SearchRequest";

    private static readonly string[] s_entryPoints =
    [
        "POST /Users", "PUT /Users/{id}", "PATCH /Users/{id}", "POST /Users/.search", "POST /.search", "POST /Groups",
    ];

    public static MatrixTheoryData<string, string> RepeatedNames() => new(
        s_entryPoints,
        ["exact", "escaped", "other case", "same value", "unknown member", "nested object"]);

    public static TheoryData<string> Entries() => [.. s_entryPoints];

    [Theory]
    [MemberData(nameof(RepeatedNames))]
    public async Task Send_ObjectRepeatsAMemberName_Returns400WithoutScimTypeOrEffect(
        string entry,
        string form
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var before = await StateAsync(host, cancellationToken);

        // Act
        using var response = await SendAsync(host, entry, before.Id, RepeatedBody(entry, form), cancellationToken);

        // Assert
        await AssertErrorAsync(response, null, Repeated, cancellationToken);
        Assert.Equal(before, await StateAsync(host, cancellationToken));
    }

    [Theory]
    [MemberData(nameof(Entries))]
    public async Task Send_SameNameOnlyInSeparateObjects_IsProcessed(
        string entry
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var before = await StateAsync(host, cancellationToken);

        // Act
        using var response = await SendAsync(host, entry, before.Id, SeparateBody(entry), cancellationToken);

        // Assert
        Assert.True(response.IsSuccessStatusCode, $"{entry} returned {(int)response.StatusCode}.");
    }

    [Theory]
    [MemberData(nameof(Entries))]
    public async Task Send_MalformedJsonWithARepeatedName_KeepsInvalidSyntaxAsItsCause(
        string entry
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await ScimProviderTestHost.StartAsync(new ScimProviderTestPolicy(), cancellationToken);
        var before = await StateAsync(host, cancellationToken);
        var malformed = RepeatedBody(entry, "exact")[..^1] + ",}";

        // Act
        using var response = await SendAsync(host, entry, before.Id, malformed, cancellationToken);

        // Assert
        await AssertErrorAsync(
            response,
            "invalidSyntax",
            "The request does not contain valid JSON.",
            cancellationToken);

        Assert.Equal(before, await StateAsync(host, cancellationToken));
    }

    private static (string Name, string First, string Second, string Nested, string Separate) Parts(
        string entry
    ) => entry switch
    {
        "POST /Users" or "PUT /Users/{id}" => ("userName", $"\"{Marker}\"", "\"other\"", """
            "name":{"givenName":"a","givenName":"b"}
            """, """
            "name":{"givenName":"a"},"emails":[{"value":"a@example.com"},{"value":"b@example.com"}]
            """),
        "PATCH /Users/{id}" => ("Operations", $$"""[{"op":"replace","path":"userName","value":"{{Marker}}"}]""",
            """[{"op":"replace","path":"userName","value":"other"}]""", """
            "Operations":[{"op":"replace","op":"add","path":"nickName","value":"n"}]
            """, """
            "Operations":[{"op":"replace","path":"nickName","value":"n"},{"op":"replace","path":"title","value":"t"}]
            """),
        "POST /Groups" => ("displayName", $"\"{Marker}\"", "\"other\"", """
            "members":[{"value":"a","value":"b"}]
            """, """
            "externalId":"separate"
            """),
        _ => ("filter", "\"userName pr\"", $"\"userName eq \\\"{Marker}\\\"\"", """
            "unknown":{"a":1,"a":2}
            """, """
            "count":1
            """),
    };

    private static string Schema(
        string entry
    ) => entry switch
    {
        "POST /Users" or "PUT /Users/{id}" => UserSchema,
        "PATCH /Users/{id}" => PatchSchema,
        "POST /Groups" => GroupSchema,
        _ => SearchSchema,
    };

    private static string RepeatedBody(
        string entry,
        string form
    )
    {
        var (name, first, second, nested, _) = Parts(entry);
        var escaped = string.Create(CultureInfo.InvariantCulture, $"\\u{(int)name[0]:x4}{name[1..]}");
        var members = form switch
        {
            "exact" => $"\"{name}\":{first},\"{name}\":{second}",
            "escaped" => $"\"{name}\":{first},\"{escaped}\":{second}",
            "other case" => $"\"{name}\":{first},\"{name.ToUpperInvariant()}\":{second}",
            "same value" => $"\"{name}\":{first},\"{name}\":{first}",
            "unknown member" => $"\"{name}\":{first},\"unknown\":1,\"unknown\":2",
            _ => entry == "PATCH /Users/{id}"
                ? nested.Trim()
                : $"\"{name}\":{first},{nested.Trim()}",
        };

        return $$"""{"schemas":["{{Schema(entry)}}"],{{members}}}""";
    }

    private static string SeparateBody(
        string entry
    )
    {
        var (name, first, _, _, separate) = Parts(entry);
        var members = entry == "PATCH /Users/{id}"
            ? separate.Trim()
            : $"\"{name}\":{first},{separate.Trim()}";

        return $$"""{"schemas":["{{Schema(entry)}}"],{{members}}}""";
    }

    private static async Task<HttpResponseMessage> SendAsync(
        ScimProviderTestHost host,
        string entry,
        string id,
        string body,
        CancellationToken cancellationToken
    )
    {
        var parts = entry.Split(' ');

        return await host.SendAsync(
            new HttpMethod(parts[0]),
            parts[1]
                .Replace("{id}", id, StringComparison.Ordinal),
            cancellationToken,
            body);
    }

    private static async Task<(string Id, string User, int Groups, int Journal)> StateAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    )
    {
        if (await host.CountAsync<ScimUser>(cancellationToken) == 0)
        {
            await host.CreateUserAsync("existing", cancellationToken);
        }

        var users = await host.ReadAsync(HttpMethod.Get, "/Users", HttpStatusCode.OK, cancellationToken);
        var user = users
            .GetProperty("Resources")
            .EnumerateArray()
            .Single();

        return (Assert.IsType<string>(
                user
                    .GetProperty("id")
                    .GetString(),
                exactMatch: false), user.GetRawText(), await host.CountAsync<ScimGroup>(cancellationToken),
            await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    private static async Task AssertErrorAsync(
        HttpResponseMessage response,
        string? scimType,
        string detail,
        CancellationToken cancellationToken
    )
    {
        using var error = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(
            ScimProviderTestHost.ErrorSchema,
            Assert
                .Single(
                    error
                        .RootElement
                        .GetProperty("schemas")
                        .EnumerateArray())
                .GetString());

        Assert.Equal(
            "400",
            error
                .RootElement
                .GetProperty("status")
                .GetString());

        Assert.Equal(
            scimType,
            error.RootElement.TryGetProperty("scimType", out var type)
                ? type.GetString()
                : null);

        Assert.Equal(
            detail,
            error
                .RootElement
                .GetProperty("detail")
                .GetString());
    }
}
