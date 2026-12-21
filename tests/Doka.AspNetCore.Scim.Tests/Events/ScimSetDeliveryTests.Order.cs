using System.Net.Http.Headers;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Microsoft.AspNetCore.Http;

namespace Doka.AspNetCore.Scim.Tests.Events;

public sealed partial class ScimSetDeliveryTests
{
    private const string PushWorkerCategory = "ScimPushWorker";

    [Fact]
    public async Task PostPoll_OtherMediaTypeWithAnUndecodableBody_Returns415WithAccept()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        using var content = new ByteArrayContent([0x1f, 0x8b, 0x00, 0x01]);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/scim+json");
        content.Headers.ContentEncoding.Add("gzip");

        // Act
        using var response = await host.Client.PostAsync(
            new Uri(PollPath, UriKind.Relative),
            content,
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Equal(["application/json"], response.Headers.GetValues("Accept"));
    }

    [Fact]
    public async Task PostPush_DisclosureChangesWhileAnInvalidCompactSetIsRead_Returns409()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/pending", cancellationToken);
        var original = await host.OriginalAsync("account", id, cancellationToken);

        // Act
        using var response = await PushWithDisclosureChangeDuringBodyAsync(host, original + " ", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task PostPoll_AcknowledgmentWithErrorsWithoutAContentLanguage_KeepsTheAcknowledgedSetPending()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var id = await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        using (var delivered = await host.PostJsonAsync(PollPath, """{"returnImmediately":true}""", cancellationToken))
        {
            Arranged(delivered.StatusCode == HttpStatusCode.OK, "the first poll delivered the event");
        }

        using (var refused = await host.PostJsonAsync(
            PollPath,
            $$$"""
            {"ack":["{{{id}}}"],"setErrs":{"other":{"err":"invalid_request","description":"Invalid."}},
            "returnImmediately":true}
            """,
            cancellationToken))
        {
            Arranged(refused.StatusCode == HttpStatusCode.BadRequest, "the acknowledgment was refused");
        }

        // Act
        using var again = await host.PostJsonAsync(PollPath, """{"returnImmediately":true}""", cancellationToken);
        using var body = JsonDocument.Parse(await again.Content.ReadAsByteArrayAsync(cancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.True(
            body
                .RootElement
                .GetProperty("sets")
                .TryGetProperty(id, out _));
    }

    [Fact]
    public async Task PostPoll_FeedAndDisclosureChangeBeforeTheReply_Returns404()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        await host.PublishAsync("account", "action", "/Users/1", cancellationToken);
        ArrangeFeedAndDisclosureChangeDuringPoll(host.Authority);

        // Act
        using var response = await host.PostJsonAsync(PollPath, """{"returnImmediately":true}""", cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task PostPoll_InvalidPollRequest_Returns400WithoutContent()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);

        // Act
        using var response = await host.PostJsonAsync(
            PollPath,
            """{"maxEvents":-1,"returnImmediately":true}""",
            cancellationToken);

        var content = await response.Content.ReadAsByteArrayAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(content);
    }

    [Fact]
    public async Task PushWorker_DirectoryListsADeniedFeed_LogsEvent1104UnderTheWorkerCategory()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var received = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        host.Authority.PushHandler = http =>
        {
            http.Response.StatusCode = 202;
            received.TrySetResult();

            return Task.CompletedTask;
        };

        await host.PublishAsync("ready", "txn", "/Users/1", cancellationToken);

        // Act
        host.Authority.Work =
        [
            new ScimPublicationRecoveryFeed(host.Actor, "denied"), new ScimPublicationRecoveryFeed(host.Actor, "ready"),
        ];

        await received.Task.WaitAsync(cancellationToken);

        // Assert
        var logged = host.Log.Entries.First(IsPushWorkerEntry);
        Assert.Equal(1104, logged.EventId);
        Assert.Equal(LogLevel.Warning, logged.Level);
    }

    [Fact]
    public async Task PushWorker_ReceiverRejectsWithARecognizedCategory_LogsEvent1106WithTheCategory()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        host.Authority.PushHandler = async http =>
        {
            http.Response.StatusCode = 400;
            http.Response.ContentType = "application/json";
            await http.Response.WriteAsync("""{"err":"invalid_key","description":"Rejected."}""", cancellationToken);
        };

        await host.PublishAsync("ready", "txn", "/Users/1", cancellationToken);

        // Act
        host.Authority.Work = [new ScimPublicationRecoveryFeed(host.Actor, "ready")];
        await host.Log.WaitForAsync(IsPushWorkerEntry, cancellationToken);

        // Assert
        var logged = host.Log.Entries.First(IsPushWorkerEntry);
        Assert.Equal(1106, logged.EventId);
        Assert.Equal(LogLevel.Warning, logged.Level);
        Assert.Contains("invalid_key", logged.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PushWorker_ReceiverAnswers500_LogsEvent1104UnderTheWorkerCategory()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        host.Authority.PushHandler = http =>
        {
            http.Response.StatusCode = 500;

            return Task.CompletedTask;
        };

        await host.PublishAsync("ready", "txn", "/Users/1", cancellationToken);

        // Act
        host.Authority.Work = [new ScimPublicationRecoveryFeed(host.Actor, "ready")];
        await host.Log.WaitForAsync(IsPushWorkerEntry, cancellationToken);

        // Assert
        var logged = host.Log.Entries.First(IsPushWorkerEntry);
        Assert.Equal(1104, logged.EventId);
        Assert.Equal(LogLevel.Warning, logged.Level);
    }

    [Fact]
    public async Task PushWorker_DirectoryFails_LogsEvent1105UnderTheWorkerCategory()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);

        // Act
        host.Authority.WorkFails = true;
        await host.Log.WaitForAsync(IsPushWorkerEntry, cancellationToken);

        // Assert
        var logged = host.Log.Entries.First(IsPushWorkerEntry);
        Assert.Equal(1105, logged.EventId);
        Assert.Equal(LogLevel.Error, logged.Level);
    }

    [Fact]
    public async Task RecoveryWorker_FirstFeedFails_LogsEvent1103AndSkipsTheRemainingFeeds()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await SetHost.StartAsync(cancellationToken);
        var resumed = new ConcurrentQueue<bool>();
        host.Authority.ResolvingRecovery = () => resumed.Enqueue(true);

        // Act
        host.Authority.RecoveryWork =
        [
            new ScimPublicationRecoveryFeed(host.Actor, "denied"), new ScimPublicationRecoveryFeed(host.Actor, "ready"),
        ];

        host.Clock.ExpireTimers();
        await host.Log.WaitForAsync(
            entry => entry.Category.EndsWith("ScimPublicationRecoveryWorker", StringComparison.Ordinal),
            cancellationToken);

        // Assert
        var logged = host.Log.Entries.First(entry => entry.Category.EndsWith(
            "ScimPublicationRecoveryWorker",
            StringComparison.Ordinal));

        Assert.Equal(1103, logged.EventId);
        Assert.Equal(LogLevel.Error, logged.Level);
        Assert.Empty(resumed);
    }

    private static void ArrangeFeedAndDisclosureChangeDuringPoll(
        Authority authority
    )
    {
        var reads = 0;
        authority.PollGrantCaptured = () =>
        {
            if (++reads == 2)
            {
                authority.DisclosureRevision = "restricted";
                authority.Incarnation = "version2";
            }
        };
    }

    private static bool IsPushWorkerEntry(
        ScimTestLog.Entry entry
    ) => entry.Category.EndsWith(PushWorkerCategory, StringComparison.Ordinal) && entry.EventId is 1104 or 1105 or 1106;
}
