namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private const string CallerHeader = "X-Caller";

    private sealed partial class BulkHost
    {
        internal async Task<TResult> UseScopeAsync<TResult>(
            Func<IServiceProvider, Task<TResult>> use
        )
        {
            await using var scope = Services.CreateAsyncScope();
            return await use(scope.ServiceProvider);
        }

        internal async Task<BulkReply> PostAsAsync(
            string caller,
            string operations,
            CancellationToken cancellationToken
        )
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("Bulk", UriKind.Relative));
            request.Headers.Add(CallerHeader, caller);
            request.Content = new StringContent(Envelope(operations, null), Encoding.UTF8, "application/scim+json");
            using var response = await Client.SendAsync(request, cancellationToken);

            return new BulkReply(
                response.StatusCode,
                JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken)));
        }

        // WHY: A stop whose token is already cancelled ends the open connections at once instead of waiting for
        // their requests, the way a host does that is killed while a request runs.
        internal Task StopAtOnceAsync() => Assert
            .IsType<WebApplication>(_app, exactMatch: false)
            .StopAsync(new CancellationToken(true));

        // WHY: Every context of this host uses the one open connection of the host, the way an application does
        // that hands its own connection to each unit of work.
        internal static async Task<BulkHost> StartOnOneConnectionAsync(
            CancellationToken cancellationToken
        )
        {
            var host = new BulkHost();
            try
            {
                await host.RunAsync(
                    "/scim",
                    null,
                    builder => builder.Services.AddDbContext<HostContext>(options
                        => options.UseSqlite(host._connection)),
                    null,
                    cancellationToken);

                return host;
            }
            catch
            {
                await host.DisposeAsync();
                throw;
            }
        }
    }
}
