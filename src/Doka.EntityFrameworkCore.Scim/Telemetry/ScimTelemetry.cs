namespace Doka.EntityFrameworkCore.Scim;

/// <summary>The activity source and the instruments of the SCIM store.</summary>
/// <remarks>
/// Both carry the assembly name, so a host subscribes with <c>AddSource</c> and <c>AddMeter</c> of that name. Tags
/// carry kinds and outcomes only, never tenants, sources, keys or values.
/// </remarks>
internal static class ScimTelemetry
{
    private const string Name = "Doka.EntityFrameworkCore.Scim";

    private static readonly ActivitySource s_source = new(Name);

    internal static readonly Meter Meter = new(Name);

    private static readonly Counter<long> s_conflicts = Meter.CreateCounter<long>(
        "doka.scim.store.conflicts",
        "{conflict}",
        "Store units rolled back because a concurrent unit changed what they decided on.");

    private static readonly Counter<long> s_repeats = Meter.CreateCounter<long>(
        "doka.scim.store.repeats",
        "{repeat}",
        "Store units the provider runs again after a rolled back conflict.");

    /// <summary>Starts an activity under the ambient one, if a listener samples it.</summary>
    internal static Activity? Start(
        string name
    ) => s_source.StartActivity(name, ActivityKind.Internal, default(ActivityContext));

    /// <summary>Starts the activity of one store unit, if a listener samples it.</summary>
    internal static Activity? StartUnit(
        ScimResourceTypeDefinition? type
    )
    {
        var activity = Start("scim.store.unit");
        if (type is not null)
        {
            activity?.SetTag("scim.resource_type", type.Name);
        }

        return activity;
    }

    /// <summary>Marks the activity as failed; returns false, so an exception filter lets the error pass on.</summary>
    internal static bool Failed(
        Activity? activity,
        Exception error
    )
    {
        activity?.SetStatus(
            ActivityStatusCode.Error,
            error.GetType()
                .Name);

        return false;
    }

    /// <summary>Returns the W3C trace context of the current activity, to hand on with work done later.</summary>
    internal static string? CurrentTraceParent() => Activity.Current is { IdFormat: ActivityIdFormat.W3C } current
        ? current.Id
        : null;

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

    /// <summary>Maps the stored W3C trace context of handed over work as a short ASCII column.</summary>
    internal static void ConfigureTraceParent(
        IConventionEntityTypeBuilder entity,
        Type type
    )
    {
        // WHY: A W3C traceparent has 55 characters.
        var property = entity.RequiredProperty(type.GetStorageProperty("TraceParent"));
        property.HasMaxLength(55);
        property.IsUnicode(false);
    }

    /// <summary>Counts a rolled back conflict of the given kind and returns its exception.</summary>
    internal static TException Conflict<TException>(
        TException error,
        string kind
    )
        where TException : Exception
    {
        s_conflicts.Add(1, new KeyValuePair<string, object?>("scim.conflict.kind", kind));

        return error;
    }

    /// <summary>Counts a repetition of a unit of the given kind.</summary>
    internal static void Repeat(
        string unit
    ) => s_repeats.Add(1, new KeyValuePair<string, object?>("scim.unit", unit));
}
