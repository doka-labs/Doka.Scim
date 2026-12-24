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

    /// <summary>Builds the full event of every write for a recipient that may not read <see cref="Hidden" />.</summary>
    private sealed class RecordingPublisher : IScimPublicationPreparer
    {
        private JsonObject? _full;

        /// <summary>The field the recipient may not read; null when it may read everything.</summary>
        internal string? Hidden { get; init; }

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
                new ScimResourceProjection(change.Type, static _ => true, (_, field) => field != Hidden),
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

        /// <summary>Lists the type and reference of every member the last full event carries, in its order.</summary>
        internal (string? Type, string? Reference)[] Members() => Assert
            .IsType<JsonArray>(
                Assert
                    .IsType<JsonObject>(_full)["Operations"])
            .SelectMany(operation => operation?["value"] as JsonArray ?? [])
            .Select(member => ((string?)member?["type"], (string?)member?["$ref"]))
            .ToArray();
    }
}
