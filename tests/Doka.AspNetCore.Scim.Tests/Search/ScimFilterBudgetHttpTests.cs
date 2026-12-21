using System.Globalization;
using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Search;

public sealed class ScimFilterBudgetHttpTests
{
    private const string Depth = "depth";
    private const string Conditions = "conditions";
    private const string Bytes = "bytes";
    private const string PatchSchema = "urn:ietf:params:scim:api:messages:2.0:PatchOp";
    private const string SearchSchema = "urn:ietf:params:scim:api:messages:2.0:SearchRequest";
    private const string BulkSchema = "urn:ietf:params:scim:api:messages:2.0:BulkRequest";

    private static readonly string[] s_queryCarriers = ["GET /Users", "GET /", "GET /Devices", "GET /Gadgets"];

    private static readonly string[] s_bodyCarriers =
    [
        "POST /Users/.search", "POST /.search", "POST /Devices/.search", "POST /Gadgets/.search", "PATCH /Users/{id}",
        "POST /Bulk",
    ];

    private static readonly string[] s_displayNameCarriers =
    [
        "GET /Devices", "GET /Gadgets", "POST /Devices/.search", "POST /Gadgets/.search",
    ];

    // WHY: Devices ship with the provider; a type the host defines itself must meet the same filter budget.
    private static readonly ScimResourceTypeDefinition s_gadget = new(
        "Gadget",
        "/Gadgets",
        new ScimSchemaDefinition(
            "urn:example:gadget",
            "Gadget",
            [new ScimAttributeDefinition("displayName", ScimAttributeType.Text)]));

    // WHY: A filter of 65536 bytes does not fit the request line a server accepts, so only carriers with a body can
    // reach the default byte budget.
    public static MatrixTheoryData<string, string> Budgets()
    {
        var data = new MatrixTheoryData<string, string>(s_queryCarriers, [Depth, Conditions]);
        foreach (var carrier in s_bodyCarriers)
        {
            foreach (var budget in new[] { Depth, Conditions, Bytes })
            {
                data.Add(carrier, budget);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Budgets))]
    public async Task Send_ExpressionExactlyAtTheDefaultBudget_IsProcessed(
        string carrier,
        string budget
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var id = await ExistingAsync(host, cancellationToken);

        // Act
        var (status, body) = await SendAsync(host, carrier, id, Expression(carrier, budget, 0), cancellationToken);

        // Assert
        Assert.True(status is 200 or 204, $"{carrier} returned {status}: {body}");
    }

    [Theory]
    [MemberData(nameof(Budgets))]
    public async Task Send_ExpressionOneBeyondTheDefaultBudget_Returns400WithoutScimTypeOrEffect(
        string carrier,
        string budget
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var id = await ExistingAsync(host, cancellationToken);
        var before = await StateAsync(host, id, cancellationToken);
        var expected = budget switch
        {
            Depth => "Too many open groups or value paths (maximum 32).",
            Conditions => "Too many atomic conditions (maximum 100).",
            _ => "Too many decoded UTF-8 bytes (maximum 65536).",
        };

        // Act
        var (status, body) = await SendAsync(host, carrier, id, Expression(carrier, budget, 1), cancellationToken);

        // Assert
        using var error = JsonDocument.Parse(body);
        Assert.Equal(400, status);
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

        Assert.False(error.RootElement.TryGetProperty("scimType", out _));
        Assert.Equal(
            expected,
            error
                .RootElement
                .GetProperty("detail")
                .GetString());

        Assert.DoesNotContain("allowed", body, StringComparison.Ordinal);
        Assert.Equal(before, await StateAsync(host, id, cancellationToken));
    }

    private static Task<ScimProviderTestHost> StartAsync(
        CancellationToken cancellationToken
    )
    {
        var policy = new ScimProviderTestPolicy
        {
            MountedTypes = [.. ScimResourceCatalog.Standard.ResourceTypes, s_gadget],
        };

        policy.ProvisionedTypes.Add("Device");
        policy.ProvisionedTypes.Add("Gadget");

        return ScimProviderTestHost.StartAsync(policy, cancellationToken);
    }

    private static async Task<string> ExistingAsync(
        ScimProviderTestHost host,
        CancellationToken cancellationToken
    ) => Assert.IsType<string>(
        (await host.CreateUserAsync(
            "allowed",
            cancellationToken,
            """
                ,"emails":[{"value":"allowed@example.com","type":"work"}]
                """.Trim()))
        .GetProperty("id")
        .GetString(),
        exactMatch: false);

    private static async Task<(string User, int Journal)> StateAsync(
        ScimProviderTestHost host,
        string id,
        CancellationToken cancellationToken
    )
    {
        var user = await host.ReadAsync(HttpMethod.Get, "/Users/" + id, HttpStatusCode.OK, cancellationToken);
        return (user.GetRawText(), await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    private static bool IsPath(
        string carrier
    ) => carrier is "PATCH /Users/{id}" or "POST /Bulk";

    private static string Expression(
        string carrier,
        string budget,
        int beyond
    )
    {
        var literal = IsPath(carrier)
            ? "type eq \"work\""
            : s_displayNameCarriers.Contains(carrier)
                ? "displayName eq \"allowed\""
                : "userName eq \"allowed\"";

        // WHY: The value path of a PATCH path already is one open level.
        var groups = 32
            + beyond
            - (IsPath(carrier)
                ? 1
                : 0);

        var inner = budget switch
        {
            Depth => new string('(', groups) + literal + new string(')', groups),
            Conditions => string.Join(" or ", Enumerable.Repeat(literal, 100 + beyond)),
            _ => literal + " or " + literal[..^1],
        };

        if (budget != Bytes)
        {
            return Wrap(carrier, inner);
        }

        var missing = 65536
            + beyond
            - Wrap(carrier, inner + "\"")
                .Length;

        return Wrap(carrier, inner + new string('x', missing) + "\"");
    }

    private static string Wrap(
        string carrier,
        string filter
    ) => IsPath(carrier)
        ? "emails[" + filter + "].display"
        : filter;

    private static async Task<(int Status, string Body)> SendAsync(
        ScimProviderTestHost host,
        string carrier,
        string id,
        string expression,
        CancellationToken cancellationToken
    )
    {
        var parts = carrier.Split(' ');
        var path = parts[1]
            .Replace("{id}", id, StringComparison.Ordinal);

        var json = JsonSerializer.Serialize(expression);
        var patch =
            $$"""{"schemas":["{{PatchSchema}}"],"Operations":[{"op":"replace","path":{{json}},"value":"shown"}]}""";

        if (carrier == "POST /Bulk")
        {
            var bulk = await host.ReadAsync(
                HttpMethod.Post,
                path,
                HttpStatusCode.OK,
                cancellationToken,
                $$"""{"schemas":["{{BulkSchema}}"],"Operations":["""
                + $$"""{"method":"PATCH","path":"/Users/{{id}}","data":{{patch}}}]}""");

            var operation = bulk
                .GetProperty("Operations")
                .EnumerateArray()
                .Single();

            return (int.Parse(
                Assert.IsType<string>(
                    operation
                        .GetProperty("status")
                        .GetString(),
                    exactMatch: false),
                CultureInfo.InvariantCulture), operation.TryGetProperty("response", out var response)
                ? response.GetRawText()
                : "");
        }

        using var reply = parts[0] == "GET"
            ? await host.SendAsync(
                HttpMethod.Get,
                (path == "/"
                    ? ""
                    : path)
                + "?filter="
                + Uri.EscapeDataString(expression),
                cancellationToken)
            : await host.SendAsync(
                new HttpMethod(parts[0]),
                path,
                cancellationToken,
                parts[0] == "PATCH"
                    ? patch
                    : $$"""{"schemas":["{{SearchSchema}}"],"filter":{{json}}}""");

        return ((int)reply.StatusCode, await reply.Content.ReadAsStringAsync(cancellationToken));
    }
}
