using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Projection;

namespace Doka.AspNetCore.Scim.Tests.Rest;

/// <summary>
///     The full event of a merge patch names the removal of a <c>$ref</c>, which the customer format cannot express.
/// </summary>
public sealed partial class ScimRestEndpointTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Patch_ManagerIdBesideAStoredReference_PublishesTheRemovalOfTheReference(
        bool sets
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var publisher = new RecordingPublisher();
        await using var host = await ScimRestTestHost.StartAsync(
            cancellationToken,
            Publishing(publisher),
            BossChannel());

        var (_, _, second) = await CreateManagedUserAsync(host, cancellationToken);
        var boss = sets
            ? "\"" + second + "\""
            : "null";

        // Act
        var answer = await host.SendAsync(
            HttpMethod.Patch,
            "/users/P-1",
            cancellationToken,
            $$"""{"boss":{{boss}} }""");

        // Assert
        Assert.True(answer.Status == HttpStatusCode.OK, answer.Text);
        Assert.Equal(
            [
                (sets
                    ? "replace"
                    : "remove", "manager.value"),
                ("remove", "manager.$ref"),
            ],
            publisher.Operations());
    }

    private static ScimProviderTestPolicy Publishing(
        RecordingPublisher publisher
    ) => new()
    {
        ConfigureServices = services => services.AddSingleton<IScimPublicationPreparer>(publisher),
    };

    /// <summary>Builds the full event of every write for a recipient that may see everything.</summary>
    private sealed class RecordingPublisher : IScimPublicationPreparer
    {
        private JsonObject? _full;

        public Task<IReadOnlyList<ScimPreparedPublication>> PrepareAsync(
            ScimPublicationChange change,
            ScimPublicationState state,
            CancellationToken cancellationToken
        )
        {
            _full = state.Full(
                change,
                new ScimProvisioningScope(ScimProviderTestPolicy.TenantId, ScimProviderTestPolicy.SourceId, "reader")
                    .WithServiceBase(new Uri("https://scim.example/scim/v2/")),
                new ScimResourceProjection(change.Type, static _ => true, static (_, _) => true),
                static _ => true);

            return Task.FromResult<IReadOnlyList<ScimPreparedPublication>>([]);
        }

        /// <summary>Lists the operation and attribute of the last full event, without the schema of the path.</summary>
        internal (string? Op, string? Path)[] Operations() => Assert
            .IsType<JsonArray>(
                Assert
                    .IsType<JsonObject>(_full)["Operations"])
            .Select(operation => ((string?)operation?["op"], ((string?)operation?["path"])
                ?.Split(':')[^1]))
            .ToArray();
    }
}
