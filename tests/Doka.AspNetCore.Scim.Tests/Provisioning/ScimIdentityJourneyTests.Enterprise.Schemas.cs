using System.Net.Http.Headers;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

public sealed partial class ScimIdentityJourneyTests
{
    [Fact]
    public async Task PatchSchemas_WithdrawingAnEmptyEnterpriseExtension_RemovesTheSchema()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (route, _) = await CreateEnterpriseUserAsync(false, cancellationToken);

        // Act
        using var change = await WithdrawEnterpriseSchemaAsync(route, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, change.StatusCode);
        using var read = await SendAsync(HttpMethod.Get, route, "source-a", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var persisted = await ReadAsync(read, cancellationToken);
        Assert.Equal(
            "schema-test",
            persisted
                .RootElement
                .GetProperty("userName")
                .GetString());

        Assert.DoesNotContain(
            persisted
                .RootElement
                .GetProperty("schemas")
                .EnumerateArray(),
            id => id.ValueEquals(ScimIdentitySchemas.EnterpriseUser.Id));
    }

    [Fact]
    public async Task PatchSchemas_WithdrawingAPopulatedEnterpriseExtension_Returns400WithoutChange()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var (route, createdTag) = await CreateEnterpriseUserAsync(true, cancellationToken);

        // Act
        using var change = await WithdrawEnterpriseSchemaAsync(route, cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, change.StatusCode);
        using var read = await SendAsync(HttpMethod.Get, route, "source-a", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var persisted = await ReadAsync(read, cancellationToken);
        Assert.Contains(
            persisted
                .RootElement
                .GetProperty("schemas")
                .EnumerateArray(),
            id => id.ValueEquals(ScimIdentitySchemas.EnterpriseUser.Id));

        Assert.Equal(
            "Research",
            persisted
                .RootElement
                .GetProperty(ScimIdentitySchemas.EnterpriseUser.Id)
                .GetProperty("department")
                .GetString());

        Assert.Equal(createdTag, read.Headers.ETag);
    }

    [Fact]
    public async Task PatchSchemas_RemoveWithdrawAndAddInOneRequest_KeepsTheExtensionWithTheNewValue()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var extension = ScimIdentitySchemas.EnterpriseUser.Id;
        var (route, _) = await CreateEnterpriseUserAsync(true, cancellationToken);
        var operations = new object[]
        {
            new
            {
                op = "remove",
                path = extension + ":department",
            },
            new
            {
                op = "replace",
                path = "schemas",
                value = new[] { ScimIdentitySchemas.User.Id },
            },
            new
            {
                op = "add",
                path = extension + ":division",
                value = "Engineering",
            },
        };

        // Act
        using var update = await SendAsync(
            HttpMethod.Patch,
            route,
            "source-a",
            JsonSerializer.Serialize(
                new
                {
                    schemas = s_releasePatchSchemas,
                    Operations = operations,
                }),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        using var finalRead = await SendAsync(HttpMethod.Get, route, "source-a", cancellationToken);
        using var final = await ReadAsync(finalRead, cancellationToken);
        var enterprise = final.RootElement.GetProperty(extension);
        Assert.Equal(
            "Engineering",
            enterprise
                .GetProperty("division")
                .GetString());

        Assert.False(enterprise.TryGetProperty("department", out _));
        Assert.Contains(
            final
                .RootElement
                .GetProperty("schemas")
                .EnumerateArray(),
            id => id.ValueEquals(extension));
    }

    private async Task<(string Route, EntityTagHeaderValue? ETag)> CreateEnterpriseUserAsync(
        bool populated,
        CancellationToken cancellationToken
    )
    {
        var extension = ScimIdentitySchemas.EnterpriseUser.Id;
        var input = new Dictionary<string, object>
        {
            ["schemas"] = new[] { ScimIdentitySchemas.User.Id, extension },
            ["userName"] = "schema-test",
        };

        if (populated)
        {
            input[extension] = new { department = "Research" };
        }

        using var created = await SendAsync(
            HttpMethod.Post,
            "Users",
            "source-a",
            JsonSerializer.Serialize(input),
            cancellationToken);

        RequireOutcome(HttpStatusCode.Created, created.StatusCode);
        using var initial = await ReadAsync(created, cancellationToken);

        return ("Users/"
            + initial
                .RootElement
                .GetProperty("id")
                .GetString(), created.Headers.ETag);
    }

    private Task<HttpResponseMessage> WithdrawEnterpriseSchemaAsync(
        string route,
        CancellationToken cancellationToken
    ) => SendAsync(
        HttpMethod.Patch,
        route,
        "source-a",
        JsonSerializer.Serialize(
            new
            {
                schemas = s_releasePatchSchemas,
                Operations = new[]
                {
                    new
                    {
                        op = "replace",
                        path = "schemas",
                        value = new[] { ScimIdentitySchemas.User.Id },
                    },
                },
            }),
        cancellationToken);
}
