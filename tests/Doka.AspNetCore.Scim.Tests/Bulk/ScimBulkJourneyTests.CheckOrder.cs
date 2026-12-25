using Doka.AspNetCore.Scim.Tests.Admission;
using Doka.AspNetCore.Scim.Tests.Hosting;
using Doka.Scim.Protocol.Admission;

namespace Doka.AspNetCore.Scim.Tests.Bulk;

public sealed partial class ScimBulkJourneyTests
{
    private const string ConflictingProjection = "Bulk?attributes=displayName&excludedAttributes=title";

    [Fact]
    public async Task OptionsBulk_WithoutDiscoveryGrant_Returns404BeforeTheMethodAnswer()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.DiscoveryUnavailable = true;
        using var request = new HttpRequestMessage(HttpMethod.Options, new Uri("Bulk", UriKind.Relative));

        // Act
        using var response = await host.Client.SendAsync(request, cancellationToken);
        using var error = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancellationToken));

        // Assert
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("The Bulk endpoint is unavailable.", Text(error.RootElement, "detail"));
    }

    [Fact]
    public async Task PostBulk_DisabledInsideATransactionOfTheHost_Returns501BeforeTheTransactionCheck()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var filter = new HostTransactionFilter(false);
        await using var host = await BulkHost.StartAsync(
            builder => builder.Services.AddSingleton<IStartupFilter>(filter),
            cancellationToken);

        host.Isolation.BulkDisabled = true;
        filter.Enabled = true;

        // Act
        using var reply = await host.PostAsync(OneUser, cancellationToken);
        filter.Enabled = false;

        // Assert
        Assert.Equal(HttpStatusCode.NotImplemented, reply.Status);
        Assert.Equal("Bulk is disabled.", Text(reply.Root, "detail"));
    }

    [Fact]
    public async Task PostBulk_ConflictingProjectionInsideATransactionOfTheHost_Returns500BeforeTheSelection()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var filter = new HostTransactionFilter(false);
        await using var host = await BulkHost.StartAsync(
            builder => builder.Services.AddSingleton<IStartupFilter>(filter),
            cancellationToken);

        filter.Enabled = true;

        // Act
        using var reply = await host.PostEnvelopeAsync(ConflictingProjection, BulkBody(OneUser), cancellationToken);
        filter.Enabled = false;

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, reply.Status);
        ScimTestExchange.AssertFailureDetail(
            "A Bulk request cannot run inside a host transaction.",
            Text(reply.Root, "detail"));
    }

    [Fact]
    public async Task PostBulk_ConflictingProjectionWithAnOversizedBody_Returns400BeforeTheBodyIsRead()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var host = await BulkHost.StartAsync(cancellationToken);
        host.Isolation.Capabilities = BulkLimits(3, 768);

        // Act
        using var reply = await host.PostEnvelopeAsync(
            ConflictingProjection,
            BulkBody(OneUser)
                .PadRight(2048),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, reply.Status);
        Assert.Equal("Only one attribute projection can be specified.", Text(reply.Root, "detail"));
    }

    [Fact]
    public async Task PostBulk_OversizedBody_Returns413BeforeAnyAdmission()
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var probe = new ScimAdmissionProbe(new ScimAdmissionOptions { Capacity = 2 });
        await using var host = await BulkHost.StartAsync(
            builder => builder.Services.AddSingleton<IScimAdmissionCoordinator>(probe),
            cancellationToken);

        host.Isolation.Capabilities = BulkLimits(3, 768);
        probe.Reset();

        // Act
        using var reply = await host.PostEnvelopeAsync(
            "Bulk",
            BulkBody(OneUser)
                .PadRight(2048),
            cancellationToken);

        // Assert
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, reply.Status);
        Assert.Equal(0, probe.Entries);
    }
}
