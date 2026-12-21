using Microsoft.Extensions.Hosting;

namespace Doka.Scim.ReferenceHost;

[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class ReferenceSearchValidation : IHostedLifecycleService
{
    private readonly ReferenceAccess _access;
    private readonly IServiceProvider _services;

    public ReferenceSearchValidation(
        IServiceProvider services,
        ReferenceAccess access
    )
    {
        _services = services;
        _access = access;
    }

    public Task StartingAsync(
        CancellationToken cancellationToken
    ) => _access.ValidateSearchBindingsAsync(_services, cancellationToken);

    public Task StartAsync(
        CancellationToken cancellationToken
    ) => Task.CompletedTask;

    public Task StartedAsync(
        CancellationToken cancellationToken
    ) => Task.CompletedTask;

    public Task StoppingAsync(
        CancellationToken cancellationToken
    ) => Task.CompletedTask;

    public Task StopAsync(
        CancellationToken cancellationToken
    ) => Task.CompletedTask;

    public Task StoppedAsync(
        CancellationToken cancellationToken
    ) => Task.CompletedTask;
}
