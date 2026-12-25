using Doka.Scim.Protocol.Credentials;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    [Theory]
    [InlineData("sealedContacts", "cache", true, false)]
    [InlineData("privateContacts", "cache", true, false)]
    [InlineData("privateContacts", "source-a", false, true)]
    public async Task PatchBadge_ProtectedListSelectorWithSelectorAccess_ChangesTheBadge(
        string field,
        string actor,
        bool filtered,
        bool denySelectorField
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, publicProjection) = await CreateProtectedListBadgeAsync(field, denySelectorField, cancellationToken);
        using var prior = await SendAsync(HttpMethod.Get, publicProjection, actor, cancellationToken);
        if (prior.StatusCode != HttpStatusCode.OK
            || prior.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged badge cannot be read with a version.");
        }

        // Act
        using var response = await SendAsync(
            HttpMethod.Patch,
            publicProjection,
            actor,
            ProtectedListPatch(field, filtered),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var result = await ReadAsync(response, cancellationToken);
        Assert.False(result.RootElement.TryGetProperty(field, out _));
        using var get = await SendAsync(HttpMethod.Get, publicProjection, actor, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using var current = await ReadAsync(get, cancellationToken);
        Assert.Equal(
            "after",
            current
                .RootElement
                .GetProperty("label")
                .GetString());

        Assert.False(prior.Headers.ETag.Equals(get.Headers.ETag));
    }

    [Theory]
    [InlineData("sealedContacts", "source-a", false)]
    [InlineData("sealedContacts", "cache", true)]
    [InlineData("sealedContacts", "cache-no-store", false)]
    [InlineData("privateContacts", "cache", true)]
    [InlineData("privateContacts", "source-a", false)]
    [InlineData("privateContacts", "source-a", true)]
    public async Task PatchBadge_ProtectedListSelectorWithoutSelectorAccess_IsForbidden(
        string field,
        string actor,
        bool denySelectorField
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, publicProjection) = await CreateProtectedListBadgeAsync(field, denySelectorField, cancellationToken);
        using var prior = await SendAsync(HttpMethod.Get, publicProjection, actor, cancellationToken);
        if (prior.StatusCode != HttpStatusCode.OK
            || prior.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged badge cannot be read with a version.");
        }

        // Act
        using var response = await SendAsync(
            HttpMethod.Patch,
            publicProjection,
            actor,
            ProtectedListPatch(field, true),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        using var result = await ReadAsync(response, cancellationToken);
        Assert.False(result.RootElement.TryGetProperty(field, out _));
        using var get = await SendAsync(HttpMethod.Get, publicProjection, actor, cancellationToken);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
        using var current = await ReadAsync(get, cancellationToken);
        Assert.Equal(
            "before",
            current
                .RootElement
                .GetProperty("label")
                .GetString());

        Assert.True(prior.Headers.ETag.Equals(get.Headers.ETag));
    }

    [Theory]
    [InlineData("sealedContacts", "cache", true, false, "updated", "second")]
    [InlineData("sealedContacts", "source-a", true, false, "first", "second")]
    [InlineData("sealedContacts", "cache", true, true, "first", "second")]
    [InlineData("sealedContacts", "cache-no-store", true, false, "first", "second")]
    [InlineData("privateContacts", "cache", true, false, "updated", "second")]
    [InlineData("privateContacts", "cache", true, true, "first", "second")]
    [InlineData("privateContacts", "source-a", true, false, "first", "second")]
    [InlineData("privateContacts", "source-a", false, true, "updated", "updated")]
    [InlineData("privateContacts", "source-a", true, true, "first", "second")]
    public async Task PatchBadge_ProtectedListSelector_ChangesTheStoredNotesOnlyWhenPermitted(
        string field,
        string actor,
        bool filtered,
        bool denySelectorField,
        string firstNote,
        string secondNote
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, publicProjection) = await CreateProtectedListBadgeAsync(field, denySelectorField, cancellationToken);

        // Act
        using var response = await SendAsync(
            HttpMethod.Patch,
            publicProjection,
            actor,
            ProtectedListPatch(field, filtered),
            cancellationToken);

        // Assert
        App.Services.GetRequiredService<Access>()
            .HiddenResponseField = null;

        var list = await ReadProtectedListAsync(field, id, cancellationToken);
        Assert.Equal(
            ["west", "east"],
            list
                .EnumerateArray()
                .Select(item => item
                    .GetProperty("value")
                    .GetString()));

        Assert.Equal(
            firstNote,
            list[0]
                .GetProperty("note")
                .GetString());

        Assert.Equal(
            secondNote,
            list[1]
                .GetProperty("note")
                .GetString());
    }

    private async Task<(string Id, string PublicProjection)> CreateProtectedListBadgeAsync(
        string field,
        bool denySelectorField,
        CancellationToken cancellationToken
    )
    {
        var (id, _) = await CreateResourceAsync(
            PrivateBadges,
            $$"""
            {"schemas":["urn:example:badge"],"label":"before","{{field}}":[{"value":"west","note":"first"},
            {"value":"east","note":"second"}]}
            """,
            "source-a",
            cancellationToken);

        Assert.IsType<PrivateListComparisonGrant>(
                App.Services.GetRequiredService<IScimProtectedPatchSelectorAuthority>())
            .ResourceId = id;

        App.Services.GetRequiredService<CacheCredentialReader>()
            .DeniedCustomField = "sealedContacts.value";

        if (denySelectorField)
        {
            App.Services.GetRequiredService<Access>()
                .HiddenResponseField = field + ".value";
        }

        return (id, PrivateBadges + "/" + id + "?attributes=id,label,meta.version");
    }

    private static string ProtectedListPatch(
        string field,
        bool filtered
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = s_patchSchemas,
            Operations = new[]
            {
                new
                {
                    op = "replace",
                    path = "label",
                    value = "after",
                },
                new
                {
                    op = "replace",
                    path = field
                        + (filtered
                            ? "[value eq \"west\"]"
                            : string.Empty)
                        + ".note",
                    value = "updated",
                },
            },
        });

    // WHY: A returned list is read through the API; a never-returned list is only observable in its protected envelope.
    private async Task<JsonElement> ReadProtectedListAsync(
        string field,
        string id,
        CancellationToken cancellationToken
    )
    {
        using var authorized = await SendAsync(
            HttpMethod.Get,
            PrivateBadges + "/" + id + "?attributes=" + field,
            "cache",
            cancellationToken);

        RequireOutcome(HttpStatusCode.OK, authorized.StatusCode);
        using var accessible = await ReadAsync(authorized, cancellationToken);
        if (accessible.RootElement.TryGetProperty(field, out var returned))
        {
            RequireDifferent("privateContacts", field);

            return returned.Clone();
        }

        RequireOutcome("privateContacts", field);
        await using var di = App.Services.CreateAsyncScope();
        var row = await di
            .ServiceProvider
            .GetRequiredService<HostContext>()
            .Set<ScimPrivateAttributeRecord>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        using var stored = JsonDocument.Parse(
            di
                .ServiceProvider
                .GetRequiredService<IScimCustomAttributeProtection>()
                .Unprotect(new ScimCustomAttributeBinding("a", "a", id, s_privateType.BaseSchema.Id), row.Envelope));

        return stored
            .RootElement
            .GetProperty("/" + field)
            .Clone();
    }

    private sealed class PrivateListComparisonGrant : IScimProtectedPatchSelectorAuthority
    {
        internal string? ResourceId { get; set; }

        public bool CanCompare(
            ScimProvisioningScope scope,
            ScimResourceTypeDefinition resourceType,
            string resourceId,
            string schemaId,
            string attributePath
        ) => scope is { TenantId: "a", SourceId: "a", ActorId: "cache" }
            && resourceType == s_privateType
            && resourceId == ResourceId
            && schemaId == s_privateType.BaseSchema.Id
            && attributePath is "privateContacts" or "privateContacts.value";
    }
}
