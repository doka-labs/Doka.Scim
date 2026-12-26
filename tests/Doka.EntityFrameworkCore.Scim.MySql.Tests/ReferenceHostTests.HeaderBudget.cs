using System.Net.Sockets;
using Doka.AspNetCore.Scim.Hosting;
using Doka.Scim.ReferenceHost;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;

namespace Doka.EntityFrameworkCore.Scim.MySql.Tests;

public sealed partial class ReferenceHostTests
{
    private const int ConfiguredHeaderBytes = 1024;

    [Fact]
    public async Task Start_ReferenceHostWithoutHeaderOverride_ExposesTheKestrelDefaultBudget()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        await using var app = await StartLimitedHostAsync(null, cancellationToken);
        await using var running = app.StopWhenDisposed();

        // Assert
        Assert.Equal(
            32768,
            app.Services.GetRequiredService<ScimKestrelLimits>()
                .TotalHeaderBytes);
    }

    // WHY: The reference host answers plain HTTP with 403 from its transport security, which only runs once the
    // server has accepted the header section.
    [Theory]
    [InlineData("/scim/v2/ServiceProviderConfig", HttpStatusCode.Forbidden)]
    [InlineData("/outside-scim", HttpStatusCode.Forbidden)]
    public async Task ReferenceHostConfiguredHeaderBudget_HeaderLinesOfExactlyTheBudget_ReachTheApplication(
        string path,
        HttpStatusCode expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = await StartLimitedHostAsync(
            limits => limits.MaxRequestHeadersTotalSize = ConfiguredHeaderBytes,
            cancellationToken);

        await using var running = app.StopWhenDisposed();

        var lines = HeaderLines(ConfiguredHeaderBytes);

        // Act
        var statusLine = await SendHeaderLinesAsync(app, path, lines, cancellationToken);

        // Assert
        Assert.Equal(
            ConfiguredHeaderBytes,
            app.Services.GetRequiredService<ScimKestrelLimits>()
                .TotalHeaderBytes);

        Assert.Equal(ConfiguredHeaderBytes, Encoding.ASCII.GetByteCount(lines));
        Assert.StartsWith(
            FormattableString.Invariant($"HTTP/1.1 {(int)expected} "),
            statusLine,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("/scim/v2/ServiceProviderConfig")]
    [InlineData("/outside-scim")]
    public async Task ReferenceHostConfiguredHeaderBudget_HeaderLinesOneByteOverTheBudget_Return431ForEveryRoute(
        string path
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var app = await StartLimitedHostAsync(
            limits => limits.MaxRequestHeadersTotalSize = ConfiguredHeaderBytes,
            cancellationToken);

        await using var running = app.StopWhenDisposed();

        var lines = HeaderLines(ConfiguredHeaderBytes + 1);

        // Act
        var statusLine = await SendHeaderLinesAsync(app, path, lines, cancellationToken);

        // Assert
        Assert.Equal(ConfiguredHeaderBytes + 1, Encoding.ASCII.GetByteCount(lines));
        Assert.Equal("HTTP/1.1 431 Request Header Fields Too Large", statusLine);
    }

    private static async Task<WebApplication> StartLimitedHostAsync(
        Action<KestrelServerLimits>? limits,
        CancellationToken cancellationToken
    )
    {
        var settings = new Dictionary<string, string?>
        {
            ["Authentication:Authority"] = Issuer,
            ["Authentication:Audience"] = Audience,
            ["ConnectionStrings:Scim"] = "Server=127.0.0.1;Port=1;Database=unused",
            ["Scim:ServiceBase"] = "https://service.example/scim/v2",
            ["Urls"] = "http://127.0.0.1:0",
        };

        ConfigureClient(settings, 0, "test-subject", "test-tenant", false);
        var builder = WebApplication.CreateBuilder();

        // WHY: Kestrel reads endpoints and certificates from its configuration section, but not its limits, so an
        // operator sets them in code before the reference host registers SCIM.
        if (limits is not null)
        {
            builder.WebHost.ConfigureKestrel(options => limits(options.Limits));
        }

        builder.Configuration.AddInMemoryCollection(settings);
        var app = ReferenceHostApplication.Build(builder);
        await app.StartAsync(cancellationToken);

        return app;
    }

    private static string HeaderLines(
        int total
    )
    {
        const string fixedLines = "Host: local\r\nConnection: close\r\n";
        return fixedLines + "X-P: " + new string('x', total - fixedLines.Length - 7) + "\r\n";
    }

    private static async Task<string> SendHeaderLinesAsync(
        WebApplication app,
        string path,
        string lines,
        CancellationToken cancellationToken
    )
    {
        var endpoint = new Uri(app.Urls.Single());
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(endpoint.Host, endpoint.Port, cancellationToken);
        await using var stream = tcp.GetStream();
        await stream.WriteAsync(
            Encoding.ASCII.GetBytes("GET " + path + " HTTP/1.1\r\n" + lines + "\r\n"),
            cancellationToken);

        using var reader = new StreamReader(stream, Encoding.ASCII);

        return await reader.ReadLineAsync(cancellationToken) ?? string.Empty;
    }
}
