using System.Text.Json.Nodes;
using Doka.Scim.Protocol.Events;
using Doka.Scim.Protocol.Patch;
using Doka.Scim.Protocol.Projection;

namespace Doka.EntityFrameworkCore.Scim.Specification;

public abstract partial class ScimTextOrderSpecification<TServer>
{
    // WHY: The full event repeats the accepted PATCH. A publication that replayed the range selector in another order
    // than the store would not reach the stored state and would withhold the payload.
    [Theory]
    [DatabaseLines(ScimTextOrder.CodePoint, "a")]
    [DatabaseLines(ScimTextOrder.UnicodeCollation, "B")]
    public async Task PatchAsync_RangeSelectorOnACaseExactValue_PublishesTheAcceptedRequest(
        int databaseLevel,
        int efLevel,
        ScimTextOrder order,
        string bound
    )
    {
        // Arrange
        await using var database = await Server.CreateAsync(databaseLevel, efLevel, TestCancellationToken);
        await using var lab = await ScimTextOrderLab.StartAsync(database, TestCancellationToken);
        var publisher = new RecordingPublisher();
        var host = lab.Open(order, publisher);
        var type = ScimTextOrderValues.Label;
        var created = await host.Store.CreateAsync(
            ScimTextOrderValues.Scope,
            type,
            ScimResourceInputValidator.Parse(
                JsonSerializer.SerializeToUtf8Bytes(
                    new
                    {
                        schemas = new[] { type.BaseSchema.Id },
                        tags = ScimTextOrderValues.Tags,
                    }),
                type),
            TestCancellationToken);

        var patch = ScimPatchParser.Parse(
            JsonSerializer.SerializeToUtf8Bytes(
                new
                {
                    schemas = new[] { ScimMessageUris.PatchOp },
                    Operations = new[]
                    {
                        new
                        {
                            op = "remove",
                            path = $"tags[value ge \"{bound}\"]",
                        },
                    },
                }),
            type);

        // Act
        var changed = await host.Store.PatchAsync(
            ScimTextOrderValues.Scope,
            type,
            created
                .Resource
                .GetProperty("id")
                .GetString()
            ?? string.Empty,
            patch,
            null,
            TestCancellationToken);

        // Assert
        Assert.Equal(
            1,
            changed
                .Resource
                .GetProperty("tags")
                .GetArrayLength());

        Assert.NotNull(publisher.Full);
        Assert.True(publisher.Full.ContainsKey("Operations"));
    }

    private sealed class RecordingPublisher : IScimPublicationPreparer
    {
        internal JsonObject? Full { get; private set; }

        public Task<IReadOnlyList<ScimPreparedPublication>> PrepareAsync(
            ScimPublicationChange change,
            ScimPublicationState state,
            CancellationToken cancellationToken
        )
        {
            Full = state.Full(
                change,
                ScimTextOrderValues.Scope,
                new ScimResourceProjection(change.Type, static _ => true, static (_, _) => true),
                static _ => true);

            return Task.FromResult<IReadOnlyList<ScimPreparedPublication>>([]);
        }
    }
}
