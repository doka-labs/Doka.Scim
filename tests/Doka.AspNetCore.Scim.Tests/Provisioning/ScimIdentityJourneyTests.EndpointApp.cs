namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    private const string EndpointApps = "EndpointApps";

    private static readonly object s_renameEndpointApp = new
    {
        op = "replace",
        path = "applicationName",
        value = "Updated",
    };

    private static string RenameEndpointAppPatch => JsonSerializer.Serialize(
        new
        {
            schemas = s_patchSchemas,
            Operations = new[] { s_renameEndpointApp },
        });

    [Theory]
    [InlineData("""{"applicationName":"Collector"}""")]
    [InlineData("""{"applicationType":"telemetry"}""")]
    [InlineData("""{"applicationName":"Collector","applicationType":"other"}""")]
    public async Task PostEndpointApp_MissingOrUnknownRequiredField_Returns400WithoutResourceOrJournal(
        string fields
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var attributes = Assert.IsType<Dictionary<string, JsonElement>>(
            JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(fields),
            exactMatch: false);

        attributes.Add("schemas", JsonSerializer.SerializeToElement(new[] { ScimDeviceSchemas.EndpointApp.Id }));

        // Act
        using var rejected = await SendAsync(
            HttpMethod.Post,
            EndpointApps,
            DeviceActor,
            JsonSerializer.Serialize(attributes),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        using var result = await ReadAsync(rejected, cancellationToken);
        Assert.Equal(
            "invalidValue",
            result
                .RootElement
                .GetProperty("scimType")
                .GetString());

        await using var lifetime = App.Services.CreateAsyncScope();
        var db = lifetime.ServiceProvider.GetRequiredService<HostContext>();
        Assert.False(
            await db
                .Set<ScimResourceRecord>()
                .AnyAsync(cancellationToken));

        Assert.False(
            await db
                .Set<ScimJournalEntry>()
                .AnyAsync(cancellationToken));
    }

    [Theory]
    [InlineData("deviceControl", "telemetry")]
    [InlineData("telemetry", "deviceControl")]
    public async Task PatchEndpointApp_RoleChangedTogetherWithTheName_Returns400Mutability(
        string role,
        string other
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, target) = await CreateEndpointAppAsync("Original", role, cancellationToken);

        // Act
        using var invalid = await SendAsync(
            HttpMethod.Patch,
            target,
            DeviceActor,
            RenameAndRetypePatch(other),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var error = await ReadAsync(invalid, cancellationToken);
        Assert.Equal(
            "mutability",
            error
                .RootElement
                .GetProperty("scimType")
                .GetString());
    }

    // WHY: Rollback contract: the rename that precedes the refused role change must not be committed, so the app keeps
    // its version, its name and its role.
    [Theory]
    [InlineData("deviceControl", "telemetry")]
    [InlineData("telemetry", "deviceControl")]
    public async Task PatchEndpointApp_RoleChangedTogetherWithTheName_KeepsTheStoredApp(
        string role,
        string other
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, target) = await CreateEndpointAppAsync("Original", role, cancellationToken);
        using var before = await SendAsync(HttpMethod.Get, target, DeviceActor, cancellationToken);
        if (before.Headers.ETag is null)
        {
            throw new InvalidOperationException("The arranged value before.Headers.ETag is missing.");
        }

        // Act
        using var invalid = await SendAsync(
            HttpMethod.Patch,
            target,
            DeviceActor,
            RenameAndRetypePatch(other),
            cancellationToken);

        // Assert
        using var unchanged = await SendAsync(HttpMethod.Get, target, DeviceActor, cancellationToken);
        Assert.Equal(before.Headers.ETag, unchanged.Headers.ETag);
        using var stored = await ReadAsync(unchanged, cancellationToken);
        Assert.Equal(
            "Original",
            stored
                .RootElement
                .GetProperty("applicationName")
                .GetString());

        Assert.Equal(
            role,
            stored
                .RootElement
                .GetProperty("applicationType")
                .GetString());
    }

    [Theory]
    [InlineData("deviceControl")]
    [InlineData("telemetry")]
    public async Task PatchEndpointApp_NameOnly_Returns200(
        string role
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (_, target) = await CreateEndpointAppAsync("Original", role, cancellationToken);

        // Act
        using var updated = await SendAsync(
            HttpMethod.Patch,
            target,
            DeviceActor,
            RenameEndpointAppPatch,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
    }

    [Theory]
    [InlineData("deviceControl")]
    [InlineData("telemetry")]
    public async Task GetEndpointApps_RoleInAnotherCaseAndRenamedName_FindsTheRenamedAppWithItsRole(
        string role
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, target) = await CreateEndpointAppAsync("Original", role, cancellationToken);
        using var updated = await SendAsync(
            HttpMethod.Patch,
            target,
            DeviceActor,
            RenameEndpointAppPatch,
            cancellationToken);

        var filter = "applicationType eq "
            + JsonSerializer.Serialize(role.ToUpperInvariant())
            + " and applicationName eq \"updated\"";

        // Act
        using var searched = await SendAsync(
            HttpMethod.Get,
            EndpointApps + "?startIndex=1&filter=" + Uri.EscapeDataString(filter),
            DeviceActor,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, searched.StatusCode);
        using var result = await ReadAsync(searched, cancellationToken);
        var match = Assert.Single(
            result
                .RootElement
                .GetProperty("Resources")
                .EnumerateArray());

        Assert.Equal(
            "Updated",
            match
                .GetProperty("applicationName")
                .GetString());

        Assert.Equal(
            role,
            match
                .GetProperty("applicationType")
                .GetString());

        Assert.Equal(
            id,
            match
                .GetProperty("id")
                .GetString());
    }

    [Theory]
    [InlineData("deviceControl")]
    [InlineData("telemetry")]
    public async Task PostEndpointApp_SameNameAndRoleAsAnExistingApp_CreatesASecondApp(
        string role
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (id, _) = await CreateEndpointAppAsync("Updated", role, cancellationToken);

        // Act
        using var duplicate = await SendAsync(
            HttpMethod.Post,
            EndpointApps,
            DeviceActor,
            EndpointAppInput("Updated", role),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Created, duplicate.StatusCode);
        using var another = await ReadAsync(duplicate, cancellationToken);
        Assert.NotEqual(
            id,
            another
                .RootElement
                .GetProperty("id")
                .GetString());
    }

    private static string RenameAndRetypePatch(
        string other
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = s_patchSchemas,
            Operations = new[]
            {
                s_renameEndpointApp,
                new
                {
                    op = "replace",
                    path = "applicationType",
                    value = other,
                },
            },
        });

    private static string EndpointAppInput(
        string name,
        string role
    ) => JsonSerializer.Serialize(
        new
        {
            schemas = new[] { ScimDeviceSchemas.EndpointApp.Id },
            applicationName = name,
            applicationType = role,
        });

    private async Task<(string Id, string Target)> CreateEndpointAppAsync(
        string name,
        string role,
        CancellationToken cancellationToken
    )
    {
        var (id, _) = await CreateDeviceResourceAsync(EndpointApps, EndpointAppInput(name, role), cancellationToken);

        return (id, EndpointApps + "/" + id);
    }
}
