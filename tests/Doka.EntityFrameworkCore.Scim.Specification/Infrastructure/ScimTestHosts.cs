using Microsoft.Extensions.Hosting;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Ends the hosts the tests start the way an application does: stop first, then dispose.</summary>
public static class ScimTestHosts
{
    /// <summary>Extends a host with the stop-before-dispose lifecycle of the tests.</summary>
    /// <param name="host">The host the case started.</param>
    extension(
        IHost host
    )
    {
        /// <summary>Stops the host and then disposes it.</summary>
        /// <remarks>
        /// A host disposed without a stop cancels its background services as a failure; the SCIM journal worker
        /// then ends with a cancellation that the host logs as an error. Stopping first ends them as a shutdown.
        /// </remarks>
        public async ValueTask StopAndDisposeAsync()
        {
            try
            {
                await host.StopAsync(CancellationToken.None);
            }
            finally
            {
                if (host is IAsyncDisposable asynchronous)
                {
                    await asynchronous.DisposeAsync();
                }
                else
                {
                    host.Dispose();
                }
            }
        }

        /// <summary>Starts the host and returns a handle that stops it when the case disposes the handle.</summary>
        /// <remarks>
        /// Declare the handle after the host, so the handle stops the host before the host is disposed.
        /// </remarks>
        public async Task<IAsyncDisposable> StartUntilDisposedAsync(
            CancellationToken cancellationToken
        )
        {
            await host.StartAsync(cancellationToken);

            return new Stopper(host);
        }

        /// <summary>Returns a handle that stops a started host when the case disposes the handle.</summary>
        /// <remarks>
        /// Declare the handle after the host, so the handle stops the host before the host is disposed.
        /// </remarks>
        public IAsyncDisposable StopWhenDisposed() => new Stopper(host);
    }

    private sealed class Stopper : IAsyncDisposable
    {
        private readonly IHost _host;

        public Stopper(
            IHost host
        )
        {
            _host = host;
        }

        public async ValueTask DisposeAsync() => await _host.StopAsync(CancellationToken.None);
    }
}
