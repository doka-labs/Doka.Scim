using System.Net.Sockets;
using Doka.AspNetCore.Scim.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Options;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed partial class ReferenceHostTests
{
    private static readonly TimeSpan s_configuredReception = TimeSpan.FromSeconds(1);

    [Fact]
    public async Task Start_ReferenceHostWithoutReceptionOverride_ExposesTheKestrelDefaultBudget()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        await using var app = await StartLimitedHostAsync(null, cancellationToken);

        // Assert
        Assert.Equal(
            TimeSpan.FromSeconds(30),
            app.Services.GetRequiredService<ScimKestrelLimits>()
                .HeaderReception);
    }

    // WHY: The reference host answers plain HTTP with 403 from its transport security, which only runs once the
    // server has accepted the header section.
    [Theory]
    [InlineData("/scim/v2/ServiceProviderConfig")]
    [InlineData("/outside-scim")]
    public async Task ReferenceHostConfiguredReceptionBudget_CompleteHeaders_ReachTheApplication(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = await StartLimitedHostAsync(
            limits => limits.RequestHeadersTimeout = s_configuredReception,
            cancellationToken);

        // Act
        var statusLine = await SendHeaderLinesAsync(
            app,
            path,
            "Host: local\r\nConnection: close\r\n",
            cancellationToken);

        // Assert
        Assert.Equal(
            s_configuredReception,
            app.Services.GetRequiredService<ScimKestrelLimits>()
                .HeaderReception);

        Assert.StartsWith("HTTP/1.1 403 ", statusLine, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/scim/v2/ServiceProviderConfig")]
    [InlineData("/outside-scim")]
    public async Task ReferenceHostConfiguredReceptionBudget_IncompleteHeaders_Return408ForEveryRoute(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = await StartLimitedHostAsync(
            limits => limits.RequestHeadersTimeout = s_configuredReception,
            cancellationToken);

        var endpoint = new Uri(app.Urls.Single());
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(endpoint.Host, endpoint.Port, cancellationToken);
        await using var stream = tcp.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII);

        // Act
        await stream.WriteAsync(
            Encoding.ASCII.GetBytes("GET " + path + " HTTP/1.1\r\nHost: local\r\nX-Wait: "),
            cancellationToken);

        var statusLine = await reader.ReadLineAsync(cancellationToken);

        // Assert
        Assert.Equal("HTTP/1.1 408 Request Timeout", statusLine);

        // WHY: Kestrel reads its header deadline from these options; a 408 alone could also come from the
        // 30-second default.
        Assert.Equal(
            s_configuredReception,
            app.Services.GetRequiredService<IOptions<KestrelServerOptions>>()
                .Value.Limits.RequestHeadersTimeout);
    }
}
