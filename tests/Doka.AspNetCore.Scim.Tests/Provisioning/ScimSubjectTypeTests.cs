using Doka.AspNetCore.Scim.Tests.Hosting;

namespace Doka.AspNetCore.Scim.Tests.Provisioning;

/// <summary>POST /Me creates the type the host binds the subject to, whatever the request claims.</summary>
public sealed class ScimSubjectTypeTests
{
    private const string AgentSchema = "urn:example:agent";

    private static readonly ScimResourceTypeDefinition s_agent = new(
        "Agent",
        "/Agents",
        new ScimSchemaDefinition(AgentSchema, "Agent", [new ScimAttributeDefinition("label", ScimAttributeType.Text)]));

    [Fact]
    public async Task PostMe_SubjectBoundToACustomType_CreatesThatType()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);

        // Act
        using var response = await host.SendAsync(
            HttpMethod.Post,
            "/Me",
            cancellationToken,
            $$"""{"schemas":["{{AgentSchema}}"],"label":"subject"}""");

        // Assert
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var agent = await response.ReadJsonAsync(cancellationToken);
        Assert.Equal(
            "Agent",
            agent
                .GetProperty("meta")
                .GetProperty("resourceType")
                .GetString());

        Assert.Equal(
            ScimProviderTestPolicy.ServiceBase.AbsoluteUri + "/Agents/" + agent.Id(),
            response.Headers.Location?.AbsoluteUri);

        Assert.Equal(0, await host.CountAsync<ScimUser>(cancellationToken));
    }

    [Fact]
    public async Task PostMe_SchemasOfAnotherType_Returns400WithoutCreating()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken);

        // Act
        var (status, error) = await host.AnswerAsync(
            HttpMethod.Post,
            "/Me",
            cancellationToken,
            $$"""{"schemas":["{{ScimTestExchange.UserSchema}}"],"userName":"subject"}""");

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal(
            "invalidValue",
            error
                .GetProperty("scimType")
                .GetString());

        Assert.Equal(0, await host.CountAsync<ScimJournalEntry>(cancellationToken));
    }

    private static Task<ScimProviderTestHost> StartAsync(
        CancellationToken cancellationToken
    )
    {
        var policy = new ScimProviderTestPolicy
        {
            MountedTypes = [ScimIdentityResourceTypes.User, ScimIdentityResourceTypes.Group, s_agent],
            ConfigureServices = services => services.AddSingleton<IScimMeResolver, NewAgent>(),
        };

        policy.ProvisionedTypes.Add("Agent");

        return ScimProviderTestHost.StartAsync(policy, cancellationToken);
    }

    private sealed class NewAgent : IScimMeResolver
    {
        public ValueTask<ScimMeBinding?> ResolveAsync(
            ClaimsPrincipal caller,
            ScimProvisioningOperation operation,
            CancellationToken cancellationToken
        ) => ValueTask.FromResult<ScimMeBinding?>(
            new ScimMeBinding(ScimProviderTestPolicy.TenantId, ScimProviderTestPolicy.SourceId, s_agent, null));
    }
}
