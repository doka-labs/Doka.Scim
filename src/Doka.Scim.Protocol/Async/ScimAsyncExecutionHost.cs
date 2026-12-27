namespace Doka.Scim.Protocol.Async;

/// <summary>What the executor of accepted asynchronous work needs from the host that runs it.</summary>
/// <param name="Admission">Gets the coordinator that admits the work of a scan; called once per pass.</param>
/// <param name="StartExecution">
///     Starts the trace activity of one operation as a continuation of the given trace parent, or returns null.
/// </param>
/// <param name="MountedCatalogs">Lists the catalogs the host mounts at the route an operation was accepted at.</param>
/// <param name="Jitter">Draws a random value from 0 up to 1 for the wait before the next attempt.</param>
internal sealed record ScimAsyncExecutionHost(
    Func<IServiceProvider, IScimAdmissionCoordinator> Admission,
    Func<string?, IDisposable?> StartExecution,
    ScimAsyncRouteCatalogs MountedCatalogs,
    Func<double> Jitter
);
