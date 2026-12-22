using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;

namespace Doka.AspNetCore.Scim.Tests.Hosting;

public sealed partial class ScimHelpPageTests
{
    [Fact]
    public async Task GetHelp_SizeLimitOnTheBulkRoute_ShowsTheBulkByteLimitOfDiscovery()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var policy = new ScimProviderTestPolicy
        {
            Capabilities = s_capabilities,
            KestrelLimits = limits => limits.MaxRequestBodySize = 1000,
            EndpointConvention = builder =>
            {
                if (builder is RouteEndpointBuilder { RoutePattern.RawText: { } route }
                    && route.EndsWith("/Bulk", StringComparison.Ordinal))
                {
                    builder.Metadata.Add(new SizeLimit(4096));
                }
            },
        };

        await using var host = await ScimProviderTestHost.StartAsync(policy, cancellationToken);
        var configuration = await ReadAsync(host, "/ServiceProviderConfig", cancellationToken);
        var published = configuration
            .GetProperty("bulk")
            .GetProperty("maxPayloadSize")
            .GetInt32();

        // Act
        using var response = await host.SendAsync(HttpMethod.Get, HelpPath, cancellationToken);
        var page = await response.Content.ReadAsStringAsync(cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(4096, published);
        Assert.Contains("bytes per request: 4096", page, StringComparison.Ordinal);
    }

    private sealed class SizeLimit : IRequestSizeLimitMetadata
    {
        internal SizeLimit(
            long? bytes
        )
        {
            MaxRequestBodySize = bytes;
        }

        public long? MaxRequestBodySize { get; }
    }
}
