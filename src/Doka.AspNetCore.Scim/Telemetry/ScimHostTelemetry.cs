namespace Doka.AspNetCore.Scim;

/// <summary>The activity source of the SCIM host components.</summary>
/// <remarks>
/// It carries the assembly name, so a host subscribes with <c>AddSource</c> of that name. Work that an earlier request
/// handed over continues that request's trace, because background workers have no ambient trace context of their own.
/// </remarks>
internal static class ScimHostTelemetry
{
    private static readonly ActivitySource s_source = new("Doka.AspNetCore.Scim");

    /// <summary>
    /// Starts the activity of work handed over by an earlier operation, as a child of that operation's trace.
    /// </summary>
    internal static Activity? StartContinuation(
        string name,
        string? traceParent
    )
    {
        var parent = ActivityContext.TryParse(traceParent, null, out var context)
            ? context
            : default;

        return s_source.StartActivity(name, ActivityKind.Internal, parent);
    }
}
