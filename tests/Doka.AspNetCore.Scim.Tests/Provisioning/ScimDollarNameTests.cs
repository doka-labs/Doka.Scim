using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

/// <summary>RFC 7643 section 2.1 allows a dollar sign inside an attribute name.</summary>
public sealed class ScimDollarNameTests
{
    private const string Schema = "urn:example:schema:part";
    private const string PatchSchema = "urn:ietf:params:scim:api:messages:2.0:PatchOp";
    private const string SearchSchema = "urn:ietf:params:scim:api:messages:2.0:SearchRequest";

    private static readonly ScimResourceTypeDefinition s_part = new(
        "Part",
        "/Parts",
        new ScimSchemaDefinition(
            Schema,
            "Part",
            [
                new ScimAttributeDefinition("a$b", ScimAttributeType.Text),
                new ScimAttributeDefinition("label", ScimAttributeType.Text),
            ]));

    [Fact]
    public async Task GetSchema_NameWithADollarSign_PublishesTheName()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);

        // Act
        var schema = await host.ReadAsync(HttpMethod.Get, "/Schemas/" + Schema, HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.Contains(
            "a$b",
            schema
                .GetProperty("attributes")
                .EnumerateArray()
                .Select(attribute => attribute
                    .GetProperty("name")
                    .GetString()));
    }

    [Fact]
    public async Task Patch_PathWithADollarSignInTheName_ReplacesTheValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var id = await CreateAsync(host, "one", cancellationToken);

        // Act
        var patched = await host.ReadAsync(
            HttpMethod.Patch,
            "/Parts/" + id,
            HttpStatusCode.OK,
            cancellationToken,
            $$"""{"schemas":["{{PatchSchema}}"],"Operations":[{"op":"replace","path":"a$b","value":"two"}]}""");

        // Assert
        Assert.Equal("two", Value(patched));
    }

    [Theory]
    [InlineData("attributes=a$b", new[] { "a$b" })]
    [InlineData("excludedAttributes=a$b", new[] { "label" })]
    public async Task Get_ProjectionWithADollarSignInTheName_SelectsTheAttribute(
        string query,
        string[] expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var id = await CreateAsync(host, "one", cancellationToken);

        // Act
        var part = await host.ReadAsync(
            HttpMethod.Get,
            "/Parts/" + id + "?" + query,
            HttpStatusCode.OK,
            cancellationToken);

        // Assert
        Assert.Equal(
            expected,
            part
                .EnumerateObject()
                .Select(member => member.Name)
                .Where(name => name is "a$b" or "label"));
    }

    [Fact]
    public async Task PostSearch_FilterAndSortWithADollarSignInTheName_SelectsAndOrdersByTheValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        foreach (var value in new[] { "x-2", "other", "x-1" })
        {
            await CreateAsync(host, value, cancellationToken);
        }

        // Act
        var page = await host.ReadAsync(
            HttpMethod.Post,
            "/Parts/.search",
            HttpStatusCode.OK,
            cancellationToken,
            $$"""{"schemas":["{{SearchSchema}}"],"filter":"a$b sw \"x-\"","sortBy":"a$b"}""");

        // Assert
        Assert.Equal(
            ["x-1", "x-2"],
            page
                .GetProperty("Resources")
                .EnumerateArray()
                .Select(Value));
    }

    private static Task<ScimProviderTestHost> StartAsync(
        CancellationToken cancellationToken
    )
    {
        var policy = new ScimProviderTestPolicy
        {
            MountedTypes = [s_part],
            DiscoveryTypes = [s_part],
            DiscoveryRegistry = new ScimSchemaRegistry([s_part.BaseSchema]),
        };

        policy.ProvisionedTypes.Add(s_part.Name);

        return ScimProviderTestHost.StartAsync(policy, cancellationToken);
    }

    private static async Task<string> CreateAsync(
        ScimProviderTestHost host,
        string value,
        CancellationToken cancellationToken
    ) => (await host.ReadAsync(
            HttpMethod.Post,
            "/Parts",
            HttpStatusCode.Created,
            cancellationToken,
            $$"""{"schemas":["{{Schema}}"],"a$b":"{{value}}","label":"part"}"""))
        .GetProperty("id")
        .GetString()
        ?? throw new InvalidOperationException("The created part has no id.");

    private static string? Value(
        JsonElement part
    ) => part
        .GetProperty("a$b")
        .GetString();
}
