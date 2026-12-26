namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    [Theory]
    [InlineData("emails", "work home other")]
    [InlineData("phoneNumbers", "work home mobile fax pager other")]
    [InlineData("ims", "aim gtalk icq xmpp msn skype qq yahoo other")]
    [InlineData("entitlements", "")]
    [InlineData("roles", "")]
    [InlineData("x509Certificates", "")]
    [InlineData("addresses", "work home other")]
    public async Task GetUserSchema_ContactType_PublishesTheCanonicalSuggestions(
        string attribute,
        string suggestions
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        using var discovery = await SendAsync(
            HttpMethod.Get,
            "/features/Schemas/" + ScimIdentitySchemas.User.Id,
            "source-a",
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, discovery.StatusCode);
        using var schema = await ReadAsync(discovery, cancellationToken);
        var field = FindSchemaAttribute(schema.RootElement, attribute);
        Assert.True(
            field
                .GetProperty("multiValued")
                .GetBoolean());

        var type = Assert.Single(
            field
                .GetProperty("subAttributes")
                .EnumerateArray(),
            entry => entry
                .GetProperty("name")
                .ValueEquals("type"));

        var actual = type.TryGetProperty("canonicalValues", out var options)
            ? options
                .EnumerateArray()
                .Select(entry => Assert.IsType<string>(entry.GetString(), exactMatch: false))
                .Order(StringComparer.Ordinal)
                .ToArray()
            : [];

        Assert.Equal(
            suggestions
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Order(StringComparer.Ordinal),
            actual);
    }

    [Theory]
    [InlineData("emails", "User@example.test")]
    [InlineData("phoneNumbers", "tel:+4930123456")]
    [InlineData("ims", "user@example.test")]
    [InlineData("entitlements", "approve-invoices")]
    [InlineData("roles", "reviewer")]
    public async Task PostUser_HostDefinedContactTypes_RoundTripsTypeAndValue(
        string attribute,
        string value
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var values = new[]
        {
            new
            {
                type = "Partner-System",
                value,
            },
            new
            {
                type = "Another-System",
                value,
            },
        };

        var body = new Dictionary<string, object>
        {
            ["schemas"] = new[] { ScimIdentitySchemas.User.Id },
            ["userName"] = "typed-user",
            [attribute] = values,
        };

        // Act
        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            "source-a",
            JsonSerializer.Serialize(body),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        using var initial = await ReadAsync(created, cancellationToken);
        using var stored = await SendAsync(
            HttpMethod.Get,
            "Users/"
            + initial
                .RootElement
                .GetProperty("id")
                .GetString(),
            "source-a",
            cancellationToken);

        using var full = await ReadAsync(stored, cancellationToken);
        var entries = full
            .RootElement
            .GetProperty(attribute)
            .EnumerateArray()
            .OrderBy(
                entry => entry
                    .GetProperty("type")
                    .GetString(),
                StringComparer.Ordinal);

        Assert.Equal(
            values
                .OrderBy(entry => entry.type, StringComparer.Ordinal)
                .Select(entry => (entry.type, entry.value)),
            entries.Select(entry => (Assert.IsType<string>(
                entry
                    .GetProperty("type")
                    .GetString(),
                exactMatch: false), Assert.IsType<string>(
                entry
                    .GetProperty("value")
                    .GetString(),
                exactMatch: false))));
    }

    private static JsonElement FindSchemaAttribute(
        JsonElement schema,
        string name
    ) => schema
        .GetProperty("attributes")
        .EnumerateArray()
        .Single(entry => entry
            .GetProperty("name")
            .ValueEquals(name));
}
