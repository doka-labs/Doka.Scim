using Doka.Scim.Protocol.Async;

namespace Doka.EntityFrameworkCore.Scim.Specification;

/// <summary>Names states and filters of asynchronous operations that store cases share.</summary>
public static class ScimAsyncStates
{
    /// <summary>Selects every pending operation, whenever it is due and whatever it waits for.</summary>
    public static ScimAsyncDueFilter Any => new(DateTimeOffset.MaxValue, DateTimeOffset.MaxValue);

    /// <summary>Names an accepted operation that no worker has attempted.</summary>
    public static ScimAsyncAttempt Accepted(
        ScimAsyncIntent intent
    ) => new(intent, 0, DateTimeOffset.MinValue);
}
