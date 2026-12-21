namespace Doka.EntityFrameworkCore.Scim;

/// <summary>Numbers the publications of the process in the order they are staged.</summary>
/// <remarks>
/// The number is shared by all stores of the process, so a unit that starts after another one has committed stages
/// behind it on any feed. Publications of different processes that share a creation time are concurrent.
/// </remarks>
internal static class ScimPublicationStage
{
    private static long s_last;

    /// <summary>Gets the next stage of the process.</summary>
    internal static long Next() => Interlocked.Increment(ref s_last);
}
