namespace Doka.Scim.Testing;

/// <summary>Starts an isolated loopback Kestrel host using the application's real registrations and routes.</summary>
[PublicAPI]
public sealed class ScimTestHost : IAsyncDisposable, IDisposable
{
    private readonly WebApplication _app;

    private ScimTestHost(
        WebApplication app
    )
    {
        _app = app;

        // WHY: The test host starts its own Kestrel instance on a fresh loopback port, so no host-supplied client
        // or factory knows its address. The client lives exactly as long as the host and is disposed with it.
        Client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = new Uri(app.Urls.Single()),
        };
    }

    /// <summary>Gets the test client. Redirects are returned to the caller for verification.</summary>
    public HttpClient Client { get; }

    /// <summary>Gets the service provider for scoped application assertions.</summary>
    public IServiceProvider Services => _app.Services;

    /// <summary>Stops the host and disposes it with the test client, including scoped server infrastructure.</summary>
    public async ValueTask DisposeAsync()
    {
        Client.Dispose();

        // WHY: A host that is disposed without a stop logs the cancellation of its background services as critical.
        try
        {
            await _app
                .StopAsync()
                .ConfigureAwait(false);
        }
        finally
        {
            await _app
                .DisposeAsync()
                .ConfigureAwait(false);
        }
    }

    /// <summary>Does the same as <see cref="DisposeAsync" /> and blocks until it has ended.</summary>
    public void Dispose() => DisposeAsync()
        .AsTask()
        .GetAwaiter()
        .GetResult();

    /// <summary>Starts a test host on a fresh operating-system-assigned loopback port.</summary>
    public static async Task<ScimTestHost> StartAsync(
        Action<IServiceCollection> configureServices,
        Action<WebApplication> configurePipeline,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(configureServices);
        ArgumentNullException.ThrowIfNull(configurePipeline);
        var builder = WebApplication.CreateBuilder(
            new WebApplicationOptions
            {
                EnvironmentName = "Testing",
                Args = [],
            });

        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        configureServices(builder.Services);
        var app = builder.Build();
        try
        {
            configurePipeline(app);
            await app
                .StartAsync(cancellationToken)
                .ConfigureAwait(false);

            return new ScimTestHost(app);
        }
        catch
        {
            await app
                .DisposeAsync()
                .ConfigureAwait(false);

            throw;
        }
    }
}
