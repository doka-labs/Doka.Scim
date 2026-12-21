namespace Doka.Scim.Protocol.Async;

/// <summary>Atomically finalizes reserved resources and the durable completions for a dependency component.</summary>
[PublicAPI]
public interface IScimAsyncCycleStore
{
    /// <summary>
    ///     Requires all supplied requests to remain pending before any reserved identity becomes a resource.
    /// </summary>
    Task ExecuteCycleAsync(
        IReadOnlyList<ScimAsyncCycleCreate> creates,
        CancellationToken cancellationToken
    );
}
