using System.Security.Claims;
using Doka.Scim.Protocol.Bulk;
using Doka.Scim.Protocol.Channels;
using Doka.Scim.Protocol.Filters;
using Doka.Scim.Protocol.Provisioning;
using Microsoft.Extensions.DependencyInjection;

namespace Doka.Scim.Protocol.Tests.Admission;

public sealed class ScimBulkAdmissionTests
{
    [Fact]
    public async Task EnsureAccessAsync_HostFailureBeforeTheResponse_BecomesTheResultOfTheOperation()
    {
        // Act
        var error = await FailAsync(false, new InvalidOperationException("host failure"));

        // Assert
        Assert.Equal(
            500,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    // WHY: An operation result can no longer be written then, so the transport has to see the failure itself.
    [Fact]
    public async Task EnsureAccessAsync_HostFailureAfterTheResponseStarted_ReachesTheTransport()
    {
        // Act
        var error = await FailAsync(true, new InvalidOperationException("host failure"));

        // Assert
        Assert.Equal(
            "host failure",
            Assert.IsType<InvalidOperationException>(error)
                .Message);
    }

    [Fact]
    public async Task EnsureAccessAsync_CallerCancelsDuringTheHostCall_EndsTheWholeRequest()
    {
        // Arrange
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        // Act
        var error = await FailAsync(false, new OperationCanceledException(caller.Token), caller);

        // Assert
        Assert.IsType<OperationCanceledException>(error, exactMatch: false);
    }

    [Fact]
    public async Task EnsureAccessAsync_HostCancelsItsOwnCall_BecomesTheResultOfTheOperation()
    {
        // Act
        var error = await FailAsync(false, new OperationCanceledException("host timeout"));

        // Assert
        Assert.Equal(
            500,
            Assert.IsType<ScimProtocolException>(error)
                .Status);
    }

    private static async Task<Exception?> FailAsync(
        bool responseStarted,
        Exception failure,
        CancellationTokenSource? caller = null
    )
    {
        var cancellationToken = caller?.Token ?? TestContext.Current.CancellationToken;
        await using var services = new ServiceCollection()
            .AddSingleton<ILoggerFactory>(NullLoggerFactory.Instance)
            .AddSingleton<ScimChannelRegistry>(_ =>
            {
                caller?.Cancel();

                throw failure;
            })
            .BuildServiceProvider();

        var context = new ScimOperationContext(
            new ClaimsPrincipal(new ClaimsIdentity("test")),
            services,
            ScimHttpMethods.Post);

        var binding = new ScimBulkBinding(
            "tenant",
            "source",
            new Uri("https://scim.example"),
            64,
            1,
            new ScimFilterLimits());

        context.Set(binding);
        var admission = new ScimBulkAdmission(
            context,
            binding,
            new ScimBulkOptions(),
            new ScimLocalAdmission(new ScimAdmissionOptions(), TimeProvider.System),
            false,
            (() => responseStarted, cancellationToken));

        var command = new ScimBulkCommand(ScimHttpMethods.Post, ScimIdentityResourceTypes.User, null, null, null);

        return await Record.ExceptionAsync(() => admission.EnsureAccessAsync(command, cancellationToken));
    }
}
