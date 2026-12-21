using Doka.AspNetCore.Scim.Events;
using Doka.Scim.Protocol.Async;

namespace Doka.AspNetCore.Scim.Tests.Async;

public sealed partial class ScimAsyncJourneyTests
{
    /// <summary>
    /// Takes the next set of the feed: pushed to the receiver when pushing, otherwise polled and then acknowledged;
    /// returns the sets with the number of sets a poll still returns after the acknowledgement.
    /// </summary>
    private async Task<FeedDelivery> ReceiveImportSetsAsync(
        ImportScenario scenario,
        string feed,
        CancellationToken cancellationToken
    )
    {
        if (scenario.Receiver is not null)
        {
            await using var scope = App.Services.CreateAsyncScope();
            var transport = scope.ServiceProvider.GetRequiredService<ScimSetTransport>();
            if (!await transport.SendNextAsync(Authority.Principal("original"), feed, cancellationToken))
            {
                return new FeedDelivery([], 0);
            }

            if (!scenario.Receiver.Received.TryDequeue(out var received))
            {
                throw new InvalidOperationException("The transport reported a push that the receiver did not get.");
            }

            return new FeedDelivery([new DeliveredSet(received.Feed, received.Id, received.Token)], 0);
        }

        var sets = await PollImportFeedAsync(feed, null, cancellationToken);
        var remaining = sets.Count == 1
            ? (await PollImportFeedAsync(feed, sets[0].Id, cancellationToken)).Count
            : 0;

        return new FeedDelivery(sets, remaining);
    }

    private async Task<IReadOnlyList<DeliveredSet>> PollImportFeedAsync(
        string feed,
        string? acknowledged,
        CancellationToken cancellationToken
    )
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri("Events/" + feed + "/Poll", UriKind.Relative));

        request.Headers.Add("X-Actor", "original");
        request.Content = new StringContent(
            JsonSerializer.Serialize(
                new
                {
                    returnImmediately = true,
                    ack = acknowledged is null
                        ? Array.Empty<string>()
                        : [acknowledged],
                }),
            Encoding.UTF8,
            "application/json");

        using var poll = await Client.SendAsync(request, cancellationToken);
        poll.EnsureSuccessStatusCode();

        return (await ReadAsync(poll, cancellationToken))
            .GetProperty("sets")
            .EnumerateObject()
            .Select(item => new DeliveredSet(feed, item.Name, item.Value.GetString() ?? string.Empty))
            .ToArray();
    }

    /// <summary>
    /// Verifies a delivered set, records its event in the scenario, and returns its claims and only event.
    /// </summary>
    private async Task<ImportEvent> VerifyImportEventAsync(
        ImportScenario scenario,
        DeliveredSet set
    )
    {
        var claims = await ScimSetCodec.VerifyAsync(set.Token, Authority.Issuer, Authority.Audience, _authority.Key);
        var entry = claims
            .GetProperty("events")
            .EnumerateObject()
            .Single();

        scenario.Observed.Add(entry.Name);

        return new ImportEvent(set, claims, entry.Name, entry.Value);
    }

    /// <summary>Receives and verifies the full and the notice set that every published write produces.</summary>
    private async Task ConsumeImportEventsAsync(
        ImportScenario scenario,
        CancellationToken cancellationToken
    )
    {
        foreach (var feed in new[] { "full", "notice" })
        {
            var delivery = await ReceiveImportSetsAsync(scenario, feed, cancellationToken);
            await VerifyImportEventAsync(scenario, delivery.Sets.Single());
        }
    }

    private sealed record DeliveredSet(
        string Feed,
        string Id,
        string Token
    );

    private sealed record FeedDelivery(
        IReadOnlyList<DeliveredSet> Sets,
        int RemainingAfterAck
    );

    private sealed record ImportEvent(
        DeliveredSet Set,
        JsonElement Claims,
        string Name,
        JsonElement Event
    );
}
