namespace Doka.Scim.Protocol.Admission;

/// <summary>The instruments of the admission budget.</summary>
/// <remarks>
///     The meter carries the assembly name, so a host subscribes with <c>AddMeter</c> of that name. Tags carry the
///     use and the outcome only, never tenants, sources, clients or values.
/// </remarks>
internal static class ScimAdmissionTelemetry
{
    internal const string Granted = "granted";
    internal const string Occupied = "occupied";
    private static readonly Meter s_meter = new("Doka.Scim.Protocol");

    private static readonly Histogram<double> s_entries = s_meter.CreateHistogram<double>(
        "doka.scim.admission.wait.duration",
        "s",
        "Time from the request for a permit to its outcome.");

    private static readonly Histogram<double> s_active = s_meter.CreateHistogram<double>(
        "doka.scim.admission.active.duration",
        "s",
        "Time a permit was held until its work ended.");

    private static readonly Counter<long> s_unreturned = s_meter.CreateCounter<long>(
        "doka.scim.admission.unreturned",
        "{permit}",
        "Permits whose work ended but whose return the coordination store did not record.");

    /// <summary>Records how one request for a permit ended.</summary>
    internal static void Entered(
        ScimAdmissionUse use,
        long started,
        string outcome
    ) => s_entries.Record(
        Stopwatch.GetElapsedTime(started)
            .TotalSeconds,
        UseTag(use),
        new KeyValuePair<string, object?>("scim.admission.outcome", outcome));

    /// <summary>Records the end of the work under a permit.</summary>
    internal static void Ended(
        ScimAdmissionUse use,
        long started
    ) => s_active.Record(
        Stopwatch.GetElapsedTime(started)
            .TotalSeconds,
        UseTag(use));

    /// <summary>Counts a permit that stays occupied although its work ended.</summary>
    internal static void Unreturned(
        ScimAdmissionUse use
    ) => s_unreturned.Add(1, UseTag(use));

    /// <summary>Names the outcome of a request for a permit that ended with an error.</summary>
    internal static string OutcomeOf(
        Exception error,
        CancellationToken cancellationToken
    ) => error switch
    {
        OperationCanceledException when cancellationToken.IsCancellationRequested => "cancelled",
        ScimProtocolException { AdmissionRefusal: ScimAdmissionRefusal.Occupied } => Occupied,
        ScimProtocolException { AdmissionRefusal: ScimAdmissionRefusal.QueueFull } => "queue_full",
        ScimProtocolException { AdmissionRefusal: ScimAdmissionRefusal.Expired } => "expired",
        ScimProtocolException { AdmissionRefusal: null } => "refused",
        _ => "failed",
    };

    private static KeyValuePair<string, object?> UseTag(
        ScimAdmissionUse use
    ) => new(
        "scim.admission.use",
        use switch
        {
            ScimAdmissionUse.Worker => "worker",
            ScimAdmissionUse.SerialReservation => "serial_reservation",
            ScimAdmissionUse.Request => "request",
            _ => "undefined",
        });
}
