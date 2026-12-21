using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

/// <summary>A host default that a PUT rule supplies is checked against uniqueness like a client value.</summary>
public sealed class ScimPutDefaultUniquenessTests
{
    private const string BadgeSchema = "urn:example:badge";

    private static readonly JsonElement s_defaultNumber = JsonSerializer.SerializeToElement("B-1");

    private static readonly ScimResourceTypeDefinition s_badge = new(
        "Badge",
        "/Badges",
        new ScimSchemaDefinition(
            BadgeSchema,
            "Badge",
            [
                new ScimAttributeDefinition("label", ScimAttributeType.Text),
                new ScimAttributeDefinition("badgeNumber", ScimAttributeType.Text, uniqueness: ScimUniqueness.Server),
            ]));

    [Fact]
    public async Task PutBadge_DefaultTakenByAnotherBadge_Returns409UniquenessWithoutEffect()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        await CreateAsync(host, ""","badgeNumber":"B-1" """, cancellationToken);
        var id = await CreateAsync(host, ""","badgeNumber":"B-2" """, cancellationToken);
        var before = await host.ReadAsync(HttpMethod.Get, "/Badges/" + id, HttpStatusCode.OK, cancellationToken);
        var journal = await host.CountAsync<ScimJournalEntry>(cancellationToken);

        // Act
        var (status, error) = await host.AnswerAsync(
            HttpMethod.Put,
            "/Badges/" + id,
            cancellationToken,
            $$"""{"schemas":["{{BadgeSchema}}"],"label":"replaced"}""");

        var after = await host.ReadAsync(HttpMethod.Get, "/Badges/" + id, HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal(
            "uniqueness",
            error
                .GetProperty("scimType")
                .GetString());

        Assert.Equal(
            "An attribute value is already assigned.",
            error
                .GetProperty("detail")
                .GetString());

        Assert.Equal(before.GetRawText(), after.GetRawText());
        Assert.Equal(journal, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    [Fact]
    public async Task PutBadge_DefaultNoOtherBadgeHolds_StoresTheDefault()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);
        var id = await CreateAsync(host, ""","badgeNumber":"B-2" """, cancellationToken);

        // Act
        var (status, _) = await host.AnswerAsync(
            HttpMethod.Put,
            "/Badges/" + id,
            cancellationToken,
            $$"""{"schemas":["{{BadgeSchema}}"],"label":"replaced"}""");

        var after = await host.ReadAsync(HttpMethod.Get, "/Badges/" + id, HttpStatusCode.OK, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(
            "B-1",
            after
                .GetProperty("badgeNumber")
                .GetString());
    }

    private static Task<ScimProviderTestHost> StartAsync(
        CancellationToken cancellationToken
    )
    {
        var policy = new ScimProviderTestPolicy
        {
            MountedTypes = [.. ScimResourceCatalog.Standard.ResourceTypes, s_badge],
            PutPolicy = type => type.Name == "Badge"
                ? new ScimPutPolicy(type, "badge-v1", [new ScimPutRule(BadgeSchema, "badgeNumber", s_defaultNumber)])
                : null,
        };

        policy.ProvisionedTypes.Add("Badge");

        return ScimProviderTestHost.StartAsync(policy, cancellationToken);
    }

    private static async Task<string> CreateAsync(
        ScimProviderTestHost host,
        string members,
        CancellationToken cancellationToken
    ) => Assert.IsType<string>(
        (await host.ReadAsync(
            HttpMethod.Post,
            "/Badges",
            HttpStatusCode.Created,
            cancellationToken,
            $$"""{"schemas":["{{BadgeSchema}}"],"label":"original"{{members.Trim()}}}"""))
        .GetProperty("id")
        .GetString(),
        exactMatch: false);
}
