using System.IO;
using Microsoft.AspNetCore.Server.Kestrel.Core;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed partial class ScimBodyReceptionTests
{
    [Theory]
    [MemberData(nameof(NotReceivedInTime))]
    public async Task SendOverHttp2_WindowExpiresBeforeTheBodyIsComplete_Returns408WithoutEffect(
        string entry,
        int expireAt
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ScimReceptionClock();
        await using var host = await StartAsync(cancellationToken, clock: clock, protocols: HttpProtocols.Http2);
        var id = await ExistingAsync(host, cancellationToken);
        clock.Arm(expireAt);

        // Act
        using var response = await SendAsync(host, entry, id, cancellationToken);

        // Assert
        await AssertErrorAsync(response, HttpStatusCode.RequestTimeout, NotReceived, cancellationToken);
        await AssertNoEffectAsync(host, cancellationToken);
    }

    [Theory]
    [MemberData(nameof(ReceivedButNotDecodedInTime))]
    public async Task SendOverHttp2_WindowExpiresAfterTheBodyIsComplete_Returns503WithoutEffect(
        string entry,
        int expireAt
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var clock = new ScimReceptionClock();
        await using var host = await StartAsync(cancellationToken, clock: clock, protocols: HttpProtocols.Http2);
        var id = await ExistingAsync(host, cancellationToken);
        clock.Arm(expireAt);

        // Act
        using var response = await SendAsync(host, entry, id, cancellationToken);

        // Assert
        await AssertErrorAsync(response, HttpStatusCode.ServiceUnavailable, NotDecoded, cancellationToken);
        await AssertNoEffectAsync(host, cancellationToken);
    }

    [Theory]
    [MemberData(nameof(Entries))]
    public async Task SendOverHttp2_BodyTrickledBeyondTheWindow_Returns408AndServesAnotherStream(
        string entry
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await StartAsync(cancellationToken, s_window, protocols: HttpProtocols.Http2);
        var id = await ExistingAsync(host, cancellationToken);
        var (method, path) = Split(entry, id);
        var body = new TrickledContent(
            Encoding.UTF8.GetBytes(
                Body(entry)
                    .PadLeft(TrickledLength)));

        using var request = new HttpRequestMessage(
            new HttpMethod(method),
            new Uri(ScimProviderTestHost.BasePath + path, UriKind.Relative));

        request.Version = HttpVersion.Version20;
        request.VersionPolicy = HttpVersionPolicy.RequestVersionExact;
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "client");
        request.Content = body;

        // Act
        var trickling = host.Client.SendAsync(request, cancellationToken);
        await body.Started.WaitAsync(cancellationToken);
        using var beside = await host.SendAsync(HttpMethod.Get, "/Users/" + id, cancellationToken);
        var answeredBeside = !trickling.IsCompleted;
        using var response = await trickling;

        // Assert
        Assert.Equal(HttpStatusCode.OK, beside.StatusCode);
        Assert.True(answeredBeside);
        await AssertErrorAsync(response, HttpStatusCode.RequestTimeout, NotReceived, cancellationToken);
        await AssertNoEffectAsync(host, cancellationToken);
    }

    /// <summary>Sends one byte of a body every 100 ms.</summary>
    private sealed class TrickledContent : HttpContent
    {
        private readonly byte[] _body;
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

        internal TrickledContent(
            byte[] body
        )
        {
            _body = body;
            Headers.ContentType = new MediaTypeHeaderValue("application/scim+json");
        }

        internal Task Started => _started.Task;

        protected override Task SerializeToStreamAsync(
            Stream stream,
            TransportContext? context
        ) => SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(
            Stream stream,
            TransportContext? context,
            CancellationToken cancellationToken
        )
        {
            foreach (var value in _body)
            {
                await stream.WriteAsync(new[] { value }, cancellationToken);
                await stream.FlushAsync(cancellationToken);
                _started.TrySetResult();
                await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);
            }
        }

        protected override bool TryComputeLength(
            out long length
        )
        {
            length = _body.Length;

            return true;
        }
    }
}
